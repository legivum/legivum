import { spawn } from "node:child_process";
import { readdir } from "node:fs/promises";
import { setTimeout as sleep } from "node:timers/promises";

import { DeploymentContractError } from "../deployment/contract.mjs";
import { Deadline, pollWithDeadline } from "../deployment/deadline.mjs";

const barrierSql =
  "SELECT pid FROM pg_locks WHERE locktype = 'advisory' AND classid = 1280724273::oid AND objid = 1::oid AND objsubid = 2 AND mode = 'ExclusiveLock' AND granted";

// A real PostgreSQL table lock pauses pg_dump while backup.sh owns the media
// barrier. No production sleep, hook or scanner exception is introduced.
async function holdCoverTable(project, env, cwd, target = "covers") {
  const table =
    target === "migrations"
      ? 'operations."__EFMigrationsHistory"'
      : "media.book_covers";
  const child = spawn(
    "docker",
    [
      "compose",
      "--project-name",
      project,
      "exec",
      "--no-TTY",
      "database",
      "psql",
      "--no-psqlrc",
      "--username=legivum",
      "--dbname=legivum",
      "--tuples-only",
      "--no-align",
      "--quiet",
      "--set=ON_ERROR_STOP=1",
    ],
    { cwd, env, stdio: ["pipe", "pipe", "pipe"] },
  );
  let output = "";
  let error;
  let closed = false;
  const finished = new Promise((resolve) => {
    child.once("error", () => {
      error = new DeploymentContractError(
        "The recovery lock client could not start.",
      );
    });
    child.once("close", (code) => {
      closed = true;
      resolve(code);
    });
  });
  child.stdout.on("data", (chunk) => {
    output += chunk.toString();
    if (output.length > 1024) {
      error = new DeploymentContractError(
        "The recovery lock acknowledgement exceeded its budget.",
      );
      child.kill("SIGTERM");
    }
  });
  child.stderr.on("data", () => {});
  child.stdin.on("error", () => {});
  child.stdin.write(
    `BEGIN; LOCK TABLE ${table} IN ACCESS EXCLUSIVE MODE; SELECT 'TABLE_LOCKED';\n`,
  );
  const release = async () => {
    if (!closed) child.stdin.end("COMMIT;\n\\q\n");
    const timer = setTimeout(() => child.kill("SIGKILL"), 10_000);
    let code;
    try {
      code = await finished;
    } finally {
      clearTimeout(timer);
    }
    if (code !== 0)
      throw new DeploymentContractError(
        "The recovery table lock was not released cleanly.",
      );
  };
  try {
    await pollWithDeadline({
      deadline: Deadline.after(15_000),
      intervalMs: 25,
      sleep,
      attempt: async () => {
        if (error) throw error;
        if (closed)
          throw new DeploymentContractError(
            "The recovery table lock client exited early.",
          );
        return { done: output.includes("TABLE_LOCKED\n") };
      },
    });
    return release;
  } catch (error) {
    await release();
    throw error;
  }
}

export async function assertBackupDeadline({
  project,
  env,
  cwd,
  compose,
  query,
  backups,
}) {
  const before = (await readdir(backups)).sort();
  // This SELECT occurs before pg_dump; PGCONNECT_TIMEOUT cannot bound a query
  // waiting behind DDL. Keep the real table lock until backup has exited.
  const release = await holdCoverTable(project, env, cwd, "migrations");
  const started = Date.now();
  const backup = compose(project, env, [
    "run",
    "--rm",
    "--env",
    "LEGIVUM_BACKUP_TIMEOUT_SECONDS=3",
    "backup",
  ]).then(
    () => true,
    () => false,
  );
  try {
    await waitForBarrier(query);
    if (await backup)
      throw new DeploymentContractError(
        "Backup published despite its blocked-query deadline.",
      );
    if (Date.now() - started > 12_000)
      throw new DeploymentContractError(
        "Backup exceeded its bounded cleanup grace.",
      );
    await pollWithDeadline({
      deadline: Deadline.after(3000),
      intervalMs: 50,
      sleep,
      attempt: async () => ({ done: (await query(barrierSql)) === "" }),
    });
    if (
      JSON.stringify((await readdir(backups)).sort()) !== JSON.stringify(before)
    )
      throw new DeploymentContractError(
        "Timed-out backup left an artifact behind.",
      );
  } finally {
    await release();
  }
}

async function waitForBarrier(query) {
  return pollWithDeadline({
    deadline: Deadline.after(30_000),
    intervalMs: 50,
    sleep,
    attempt: async () => {
      const pid = await query(barrierSql);
      return { done: /^[1-9][0-9]*$/.test(pid), value: pid };
    },
  });
}

export async function backupWithContention({
  project,
  env,
  cwd,
  compose,
  query,
  assertWriteBlocked,
}) {
  const release = await holdCoverTable(project, env, cwd);
  const backup = compose(project, env, ["run", "--rm", "backup"]).then(
    (result) => ({ result }),
    (error) => ({ error }),
  );
  try {
    await waitForBarrier(query);
    await assertWriteBlocked();
  } finally {
    await release();
  }
  const outcome = await backup;
  if (outcome.error) throw outcome.error;
  return outcome.result;
}

export async function assertLostBackupLock({
  project,
  env,
  cwd,
  compose,
  query,
  backups,
  interrupt,
}) {
  const before = (await readdir(backups)).sort();
  const release = await holdCoverTable(project, env, cwd);
  const backup = compose(project, env, ["run", "--rm", "backup"]).then(
    () => true,
    () => false,
  );
  try {
    const pid = await waitForBarrier(query);
    if (interrupt !== undefined) {
      await interrupt();
    } else if ((await query(`SELECT pg_terminate_backend(${pid})`)) !== "t") {
      throw new DeploymentContractError(
        "The snapshot-lock backend could not be terminated.",
      );
    }
  } finally {
    await release();
  }
  if (await backup)
    throw new DeploymentContractError(
      "Backup published an artifact after its snapshot lock was lost.",
    );
  if (
    JSON.stringify((await readdir(backups)).sort()) !== JSON.stringify(before)
  ) {
    throw new DeploymentContractError(
      "Failed backup left a final or partial artifact behind.",
    );
  }
}
