import assert from "node:assert/strict";
import { readFile } from "node:fs/promises";
import test from "node:test";

const source = await readFile(
  new URL("../src/components/ServiceEditorSheet.tsx", import.meta.url),
  "utf8",
);

test("selects a group suggestion before input blur can remove it", () => {
  assert.match(source, /onPointerDown=\{\(event\) => handleGroupSuggestionPointerDown\(event, suggestion\)\}/);
  assert.match(source, /event\.preventDefault\(\)/);
  assert.match(source, /updateField\("group", suggestion\)/);
  assert.match(source, /onClick=\{\(\) => updateField\("group", suggestion\)\}/);
});
