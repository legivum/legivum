// node askServer.mjs <address> <setup token> <file> : writes down what a fresh,
// throwaway server answers. Never use a server somebody keeps books on.
import { writeFileSync } from "node:fs";
import { runScenario } from "../../src/local/test/scenario.ts";

const [base, credential, file] = process.argv.slice(2);
let cookie = "";
let csrf = "";
const send = async (method, path, { body, png, key } = {}) =>
  fetch(`${base}/api/v1${path}`, {
    method,
    body: png ?? (body === undefined ? undefined : JSON.stringify(body)),
    headers: {
      "Content-Type": png === undefined ? "application/json" : "image/png",
      Cookie: cookie,
      Origin: base,
      "X-CSRF-Token": csrf,
      ...(key === undefined ? {} : { "Idempotency-Key": key }),
    },
  });
const signedIn = await send("POST", "/setup/complete", {
  body: {
    credential,
    username: "Trial",
    password: "only for this throwaway 1",
  },
});
if (!signedIn.ok) throw new Error(`setup: ${signedIn.status.toString()}`);
cookie = signedIn.headers
  .getSetCookie()
  .map((c) => c.split(";")[0])
  .join("; ");
csrf = (await signedIn.json()).csrfToken;
const answers = await runScenario(send);
writeFileSync(file, `${JSON.stringify(answers, null, 2)}\n`);
console.log(answers.map((a) => `${a.status.toString()} ${a.step}`).join("\n"));
