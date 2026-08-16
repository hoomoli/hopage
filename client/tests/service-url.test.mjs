import assert from "node:assert/strict";
import test from "node:test";
import { loadTypeScriptModule } from "./typescript-module.mjs";

test("adds HTTP to a scheme-less IP address", async () => {
  const { normalizeServiceUrl } = await loadTypeScriptModule("../src/lib/service-url.ts");
  assert.equal(
    normalizeServiceUrl(" 192.0.2.41:3000 "),
    "http://192.0.2.41:3000"
  );
});

test("preserves explicit HTTP and HTTPS URLs", async () => {
  const { normalizeServiceUrl } = await loadTypeScriptModule("../src/lib/service-url.ts");

  assert.equal(normalizeServiceUrl("http://192.0.2.41:3000"), "http://192.0.2.41:3000");
  assert.equal(
    normalizeServiceUrl(" https://dashboard.example.com/path "),
    "https://dashboard.example.com/path"
  );
});
