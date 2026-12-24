import assert from "node:assert/strict";
import test from "node:test";
import { loadTypeScriptModule } from "./typescript-module.mjs";

test("derives balanced group panel shapes within responsive bounds", async () => {
  const {
    getGroupColumnCount,
    getGroupPanelWidth,
    getResponsiveColumnCap,
  } = await loadTypeScriptModule("../src/lib/grouped-panel-layout.ts");

  assert.equal(getGroupColumnCount(5, 5), 5);
  assert.equal(getGroupColumnCount(6, 5), 3);
  assert.equal(getGroupColumnCount(7, 5), 4);
  assert.equal(getGroupColumnCount(9, 5), 5);
  assert.equal(getGroupColumnCount(6, 2), 2);
  assert.equal(getResponsiveColumnCap(694), 5);
  assert.equal(getResponsiveColumnCap(422), 3);
  assert.equal(getResponsiveColumnCap(390), 2);
  assert.equal(getGroupPanelWidth(5, 1000), 694);
  assert.equal(getGroupPanelWidth(3, 1000), 422);
});

const panels = [
  { key: "six", width: 422, height: 474 },
  { key: "five-a", width: 694, height: 254 },
  { key: "five-b", width: 694, height: 254 },
];

function assertValidPacking(result, containerWidth, gap) {
  assert.ok(result);
  assert.equal(result.placements.length, panels.length);

  for (const placement of result.placements) {
    assert.ok(Number.isFinite(placement.x));
    assert.ok(Number.isFinite(placement.y));
    assert.ok(placement.x >= 0);
    assert.ok(placement.y >= 0);
    assert.ok(placement.x + placement.width <= containerWidth);
  }

  for (let leftIndex = 0; leftIndex < result.placements.length; leftIndex += 1) {
    for (let rightIndex = leftIndex + 1; rightIndex < result.placements.length; rightIndex += 1) {
      const left = result.placements[leftIndex];
      const right = result.placements[rightIndex];
      assert.ok(
        left.x + left.width + gap <= right.x ||
          right.x + right.width + gap <= left.x ||
          left.y + left.height + gap <= right.y ||
          right.y + right.height + gap <= left.y,
      );
    }
  }

  assert.equal(
    result.height,
    Math.max(...result.placements.map((placement) => placement.y + placement.height)),
  );
}

test("packs grouped panels deterministically across narrow and wide containers", async () => {
  const { packRectangles } = await loadTypeScriptModule("../src/lib/grouped-panel-layout.ts");
  const gap = 16;
  const narrow = packRectangles(1132, panels, gap);
  const wide = packRectangles(1842, panels, gap);

  assert.deepEqual(packRectangles(1132, panels), narrow);
  assert.deepEqual(packRectangles(1132, panels, gap), narrow);
  assert.deepEqual(packRectangles(1842, panels, gap), wide);
  assertValidPacking(narrow, 1132, gap);
  assertValidPacking(wide, 1842, gap);

  assert.deepEqual(narrow.placements[0], { ...panels[0], x: 0, y: 0 });
  assert.equal(narrow.placements[1].x, 438);
  assert.equal(narrow.placements[2].x, 438);
  assert.ok(narrow.placements[2].y > narrow.placements[1].y);
  assert.deepEqual(wide.placements.map((placement) => placement.y), [0, 0, 0]);
});

test("rejects invalid rectangle packing inputs before placement", async () => {
  const { packRectangles } = await loadTypeScriptModule("../src/lib/grouped-panel-layout.ts");

  assert.equal(packRectangles(0, panels), null);
  assert.equal(packRectangles(Number.NaN, panels), null);
  assert.equal(packRectangles(1132, [{ key: "bad-width", width: Number.POSITIVE_INFINITY, height: 1 }]), null);
  assert.equal(packRectangles(1132, [{ key: "bad-height", width: 1, height: Number.NaN }]), null);
  assert.equal(packRectangles(1132, [{ key: "zero-width", width: 0, height: 1 }]), null);
  assert.equal(packRectangles(1132, [{ key: "zero-height", width: 1, height: 0 }]), null);
  assert.equal(packRectangles(1132, [{ key: "too-wide", width: 1133, height: 1 }]), null);
});
