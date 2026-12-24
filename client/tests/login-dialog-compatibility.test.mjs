import assert from "node:assert/strict";
import { readFile } from "node:fs/promises";
import test from "node:test";

const source = await readFile(
  new URL("../src/components/LoginDialog.tsx", import.meta.url),
  "utf8",
);

test("keeps the login overlay outside native and Radix modal boundaries", () => {
  assert.match(source, /createPortal/);
  assert.match(source, /data-slot="login-dialog-overlay"/);
  assert.match(source, /role="dialog"/);
  assert.doesNotMatch(source, /<dialog(?:\s|>)/);
  assert.doesNotMatch(source, /\.showModal\(/);
  assert.doesNotMatch(source, /@\/components\/ui\/dialog/);
});
