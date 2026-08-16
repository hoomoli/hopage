import assert from "node:assert/strict";
import test from "node:test";
import { loadTypeScriptModule } from "./typescript-module.mjs";

test("uses explicit icon text when it is present", async () => {
  const { getServiceIconText } = await loadTypeScriptModule("../src/lib/service-icon.ts");

  assert.equal(getServiceIconText("Dokploy", "DK"), "DK");
});

test("derives a compact fallback from the service name", async () => {
  const { getServiceIconText } = await loadTypeScriptModule("../src/lib/service-icon.ts");

  assert.equal(getServiceIconText("Dokploy", ""), "DO");
  assert.equal(getServiceIconText("Home Assistant", "  "), "HA");
  assert.equal(
    getServiceIconText("\u54ea\u5412\u9762\u677f", ""),
    "\u54ea\u5412"
  );
});
