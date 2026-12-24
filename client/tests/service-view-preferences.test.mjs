import assert from "node:assert/strict";
import test from "node:test";
import { loadTypeScriptModule } from "./typescript-module.mjs";

function memoryStorage(initial = {}) {
  const values = new Map(Object.entries(initial));
  return {
    getItem(key) {
      return values.get(key) ?? null;
    },
    setItem(key, value) {
      values.set(key, value);
    },
    value(key) {
      return values.get(key);
    },
  };
}

test("loads safe defaults from missing or corrupt view preferences", async () => {
  const { loadServiceViewPreferences } = await loadTypeScriptModule(
    "../src/lib/service-view-preferences.ts",
  );

  assert.deepEqual(loadServiceViewPreferences(memoryStorage(), "personal"), {
    grouped: false,
    sortMode: "custom",
  });
  assert.deepEqual(
    loadServiceViewPreferences(
      memoryStorage({ "hopage.service-view.personal": "not-json" }),
      "personal",
    ),
    { grouped: false, sortMode: "custom" },
  );
});

test("stores view preferences independently for each dashboard target", async () => {
  const { loadServiceViewPreferences, saveServiceViewPreferences } = await loadTypeScriptModule(
    "../src/lib/service-view-preferences.ts",
  );
  const storage = memoryStorage();

  saveServiceViewPreferences(storage, "personal", { grouped: true, sortMode: "recent" });
  saveServiceViewPreferences(storage, "default", { grouped: false, sortMode: "name" });

  assert.deepEqual(loadServiceViewPreferences(storage, "personal"), {
    grouped: true,
    sortMode: "recent",
  });
  assert.deepEqual(loadServiceViewPreferences(storage, "default"), {
    grouped: false,
    sortMode: "name",
  });
});

test("records recent use per target and bounds retained entries", async () => {
  const { loadRecentServiceUse, recordRecentServiceUse } = await loadTypeScriptModule(
    "../src/lib/service-view-preferences.ts",
  );
  const storage = memoryStorage();

  for (let index = 0; index < 260; index += 1) {
    recordRecentServiceUse(storage, "personal", `service-${index}`, index + 1);
  }
  recordRecentServiceUse(storage, "default", "shared", 999);

  const personal = loadRecentServiceUse(storage, "personal");
  assert.equal(Object.keys(personal).length, 256);
  assert.equal(personal["service-259"], 260);
  assert.equal(personal["service-0"], undefined);
  assert.deepEqual(loadRecentServiceUse(storage, "default"), { shared: 999 });
});
