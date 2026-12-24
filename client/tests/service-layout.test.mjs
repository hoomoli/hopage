import assert from "node:assert/strict";
import test from "node:test";
import { loadTypeScriptModule } from "./typescript-module.mjs";

const services = [
  { id: "grafana", name: "Grafana", group: "Observability" },
  { id: "immich", name: "Immich", group: "Media" },
  { id: "prometheus", name: "prometheus", group: "Observability" },
  { id: "notes", name: "Notes", group: "" },
];

test("normalizes stored group order and retains the ungrouped position", async () => {
  const { normalizeGroupOrder } = await loadTypeScriptModule("../src/lib/service-layout.ts");

  assert.deepEqual(
    normalizeGroupOrder(services, ["", "Media", "Removed"]),
    ["", "Media", "Observability"],
  );
});

test("builds non-empty group summaries in persisted order", async () => {
  const { buildGroupSummaries } = await loadTypeScriptModule("../src/lib/service-layout.ts");

  assert.deepEqual(
    buildGroupSummaries(services, ["Media", "", "Observability"]),
    [
      { name: "Media", count: 1 },
      { name: "Observability", count: 2 },
    ],
  );
});

test("merges visible group order without moving the hidden ungrouped slot", async () => {
  const { mergeVisibleGroupOrder } = await loadTypeScriptModule("../src/lib/service-layout.ts");

  assert.deepEqual(
    mergeVisibleGroupOrder(["Observability", "", "Media"], ["Media", "Observability"]),
    ["Media", "", "Observability"],
  );
});

test("rejects incomplete or duplicate visible group order", async () => {
  const { mergeVisibleGroupOrder } = await loadTypeScriptModule("../src/lib/service-layout.ts");

  assert.throws(
    () => mergeVisibleGroupOrder(["Observability", "Media"], ["Media"]),
    /exactly once/,
  );
  assert.throws(
    () => mergeVisibleGroupOrder(["Observability", "Media"], ["Media", "Media"]),
    /exactly once/,
  );
});

test("applies one name sort mode inside every persisted group", async () => {
  const { buildServiceGroups } = await loadTypeScriptModule("../src/lib/service-layout.ts");

  const groups = buildServiceGroups(
    services,
    ["Media", "Observability", ""],
    "name",
    {},
  );

  assert.deepEqual(
    groups.map((group) => [group.key, group.services.map((service) => service.id)]),
    [
      ["Media", ["immich"]],
      ["Observability", ["grafana", "prometheus"]],
      ["", ["notes"]],
    ],
  );
});

test("sorts recent services newest first and unused services by name", async () => {
  const { sortServices } = await loadTypeScriptModule("../src/lib/service-layout.ts");

  assert.deepEqual(
    sortServices(services, "recent", { grafana: 100, notes: 300 }).map((service) => service.id),
    ["notes", "grafana", "immich", "prometheus"],
  );
});

test("merges a reordered visible subset without moving hidden service slots", async () => {
  const { mergeVisibleServiceOrder } = await loadTypeScriptModule("../src/lib/service-layout.ts");

  assert.deepEqual(
    mergeVisibleServiceOrder(
      ["grafana", "immich", "prometheus", "notes"],
      ["prometheus", "grafana"],
    ),
    ["prometheus", "immich", "grafana", "notes"],
  );
});

test("derives a complete grouped custom base before the first sorted drag", async () => {
  const { deriveCustomServiceOrder } = await loadTypeScriptModule("../src/lib/service-layout.ts");
  const scrambled = [
    { id: "zeta", name: "Zeta", group: "A" },
    { id: "beta", name: "Beta", group: "B" },
    { id: "alpha", name: "Alpha", group: "A" },
    { id: "able", name: "Able", group: "B" },
  ];

  assert.deepEqual(
    deriveCustomServiceOrder(scrambled, true, "name", {}, ["A", "B"]),
    ["alpha", "able", "zeta", "beta"],
  );
});
