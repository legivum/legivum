// node askServer.ts <address> <session file> <answers file> [setup token]
// Writes down what a fresh, throwaway server answers. Never use a server
// somebody keeps books on. With a setup token it only signs in and keeps the
// session, so that the same empty server can be asked again.
import { readFileSync, writeFileSync } from "node:fs";
import { runScenario } from "../../src/local/test/scenario.ts";

const [base = "", sessionFile = "", file = ""] = process.argv.slice(2);
const credential = process.argv.at(5);
let session = { cookie: "", csrf: "" };
const send: Parameters<typeof runScenario>[0] = async (
  method,
  path,
  { body, png, key } = {},
) => {
  for (;;) {
    const response = await fetch(`${base}/api/v1${path}`, {
      method,
      ...(png === undefined && body === undefined
        ? {}
        : { body: png ?? JSON.stringify(body) }),
      headers: {
        "Content-Type": png === undefined ? "application/json" : "image/png",
        Cookie: session.cookie,
        Origin: base,
        "X-CSRF-Token": session.csrf,
        ...(key === undefined ? {} : { "Idempotency-Key": key }),
      },
    });
    // Asking too fast says nothing about the answer.
    if (response.status !== 429) return response;
    const seconds = Number(response.headers.get("Retry-After") ?? 5);
    console.log(
      `too fast at ${method} ${path}, waiting ${seconds.toString()} s`,
    );
    await new Promise((done) => setTimeout(done, seconds * 1000));
  }
};
if (credential !== undefined) {
  const signedIn = await send("POST", "/setup/complete", {
    body: {
      credential,
      username: "Trial",
      password: "only for this throwaway 1",
    },
  });
  if (!signedIn.ok) throw new Error(`setup: ${signedIn.status.toString()}`);
  const cookie = signedIn.headers
    .getSetCookie()
    .map((header) => header.split(";")[0])
    .join("; ");
  session = {
    cookie,
    csrf: ((await signedIn.json()) as { csrfToken: string }).csrfToken,
  };
  writeFileSync(sessionFile, JSON.stringify(session));
} else {
  session = JSON.parse(readFileSync(sessionFile, "utf8")) as typeof session;
  // Its database was just put back: the first connections may still be lost.
  while (!(await send("GET", "/libraries?limit=20")).ok)
    await new Promise((done) => setTimeout(done, 200));
  const answers = await runScenario(send);
  writeFileSync(file, `${JSON.stringify(answers, null, 2)}\n`);
  console.log(`${answers.length.toString()} answers written`);
}
