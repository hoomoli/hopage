import assert from "node:assert/strict";
import test from "node:test";
import { loadTypeScriptModule } from "./typescript-module.mjs";

test("reads browser-populated credentials from submitted form data", async () => {
  const { readLocalCredentials } = await loadTypeScriptModule(
    "../src/lib/login-credentials.ts"
  );
  const formData = new FormData();
  formData.set("username", " admin ");
  formData.set("password", "correct horse battery staple");

  assert.deepEqual(readLocalCredentials(formData), {
    username: "admin",
    password: "correct horse battery staple",
  });
});
