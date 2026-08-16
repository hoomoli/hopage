import assert from "node:assert/strict";
import test from "node:test";
import { loadTypeScriptModule } from "./typescript-module.mjs";

test("allows only an authenticated administrator to edit the site title", async () => {
  const { canEditSiteTitle } = await loadTypeScriptModule(
    "../src/lib/site-title-access.ts"
  );

  assert.equal(canEditSiteTitle(null), false);
  assert.equal(
    canEditSiteTitle({ authenticated: false, isAdmin: true, name: null }),
    false
  );
  assert.equal(
    canEditSiteTitle({ authenticated: true, isAdmin: false, name: "regular-user" }),
    false
  );
  assert.equal(
    canEditSiteTitle({ authenticated: true, isAdmin: true, name: "admin" }),
    true
  );
});
