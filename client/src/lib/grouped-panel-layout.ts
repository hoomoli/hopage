export const GROUPED_CARD_WIDTH = 124;
export const GROUPED_GRID_GAP = 12;
export const GROUPED_PANEL_INLINE_CHROME = 26;
export const GROUPED_PANEL_GAP = 16;
export const GROUPED_MAX_COLUMNS = 5;

export type PackItem = {
  key: string;
  width: number;
  height: number;
};

export type PackPlacement = PackItem & {
  x: number;
  y: number;
};

export type PackResult = {
  placements: PackPlacement[];
  height: number;
};

type Rectangle = {
  x: number;
  y: number;
  width: number;
  height: number;
};

export function getResponsiveColumnCap(containerWidth: number) {
  const columns = Math.floor(
    (containerWidth - GROUPED_PANEL_INLINE_CHROME + GROUPED_GRID_GAP) /
      (GROUPED_CARD_WIDTH + GROUPED_GRID_GAP),
  );
  return Math.min(GROUPED_MAX_COLUMNS, Math.max(1, columns));
}

export function getGroupColumnCount(serviceCount: number, columnCap: number) {
  const rows = Math.ceil(serviceCount / columnCap);
  return Math.ceil(serviceCount / rows);
}

export function getGroupPanelWidth(columns: number, containerWidth: number) {
  const panelWidth =
    columns * GROUPED_CARD_WIDTH +
    Math.max(0, columns - 1) * GROUPED_GRID_GAP +
    GROUPED_PANEL_INLINE_CHROME;
  return Math.min(Math.max(0, containerWidth), panelWidth);
}

function intersects(left: Rectangle, right: Rectangle) {
  return left.x < right.x + right.width &&
    left.x + left.width > right.x &&
    left.y < right.y + right.height &&
    left.y + left.height > right.y;
}

function splitFreeRectangles(freeRectangles: readonly Rectangle[], used: Rectangle) {
  const split: Rectangle[] = [];

  for (const free of freeRectangles) {
    if (!intersects(free, used)) {
      split.push(free);
      continue;
    }

    if (used.x > free.x) {
      split.push({ x: free.x, y: free.y, width: used.x - free.x, height: free.height });
    }
    if (used.x + used.width < free.x + free.width) {
      split.push({
        x: used.x + used.width,
        y: free.y,
        width: free.x + free.width - used.x - used.width,
        height: free.height,
      });
    }
    if (used.y > free.y) {
      split.push({ x: free.x, y: free.y, width: free.width, height: used.y - free.y });
    }
    if (used.y + used.height < free.y + free.height) {
      split.push({
        x: free.x,
        y: used.y + used.height,
        width: free.width,
        height: free.y + free.height - used.y - used.height,
      });
    }
  }

  return split.filter((candidate, index, candidates) =>
    candidate.width > 0 &&
    candidate.height > 0 &&
    !candidates.some((other, otherIndex) =>
      otherIndex !== index &&
      other.x <= candidate.x &&
      other.y <= candidate.y &&
      other.x + other.width >= candidate.x + candidate.width &&
      other.y + other.height >= candidate.y + candidate.height,
    ),
  );
}

export function packRectangles(
  containerWidth: number,
  items: readonly PackItem[],
  gap = GROUPED_PANEL_GAP,
): PackResult | null {
  if (!Number.isFinite(containerWidth) || containerWidth <= 0 ||
      !Number.isFinite(gap) || gap < 0 ||
      items.some((item) =>
        !Number.isFinite(item.width) ||
        !Number.isFinite(item.height) ||
        item.width <= 0 ||
        item.height <= 0 ||
        item.width > containerWidth,
      )) {
    return null;
  }

  let freeRectangles: Rectangle[] = [{
    x: 0,
    y: 0,
    width: containerWidth + gap,
    height: items.reduce((total, item) => total + item.height + gap, 0),
  }];
  const placements: PackPlacement[] = [];
  let height = 0;

  for (const item of items) {
    const paddedWidth = item.width + gap;
    const paddedHeight = item.height + gap;
    let best: Rectangle | null = null;
    let bestVisibleHeight = Number.POSITIVE_INFINITY;
    let bestShortSide = Number.POSITIVE_INFINITY;

    for (const free of freeRectangles) {
      if (paddedWidth > free.width || paddedHeight > free.height) continue;

      const visibleHeight = Math.max(height, free.y + item.height);
      const shortSide = Math.min(free.width - paddedWidth, free.height - paddedHeight);
      if (!best ||
          visibleHeight < bestVisibleHeight ||
          visibleHeight === bestVisibleHeight && free.y < best.y ||
          visibleHeight === bestVisibleHeight && free.y === best.y && free.x < best.x ||
          visibleHeight === bestVisibleHeight && free.y === best.y && free.x === best.x &&
            shortSide < bestShortSide) {
        best = free;
        bestVisibleHeight = visibleHeight;
        bestShortSide = shortSide;
      }
    }

    if (!best) return null;

    const used = { x: best.x, y: best.y, width: paddedWidth, height: paddedHeight };
    placements.push({ ...item, x: used.x, y: used.y });
    height = Math.max(height, used.y + item.height);
    freeRectangles = splitFreeRectangles(freeRectangles, used);
  }

  return { placements, height };
}
