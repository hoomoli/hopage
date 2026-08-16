import assert from "node:assert/strict";
import { readFile } from "node:fs/promises";
import test from "node:test";
import React from "react";
import { renderToStaticMarkup } from "react-dom/server";
import { createServer } from "vite";

let vite;
let LanguageProvider;
let ServiceCollection;
let ServiceGrid;
let ServiceTile;
const styles = await readFile(new URL("../src/styles.css", import.meta.url), "utf8");

test.before(async () => {
  vite = await createServer({
    root: new URL("..", import.meta.url).pathname,
    appType: "custom",
    logLevel: "silent",
    server: { middlewareMode: true },
  });
  ({ LanguageProvider } = await vite.ssrLoadModule("/src/i18n.tsx"));
  ({ ServiceCollection } = await vite.ssrLoadModule("/src/components/ServiceCollection.tsx"));
  ({ ServiceGrid } = await vite.ssrLoadModule("/src/components/ServiceGrid.tsx"));
  ({ ServiceTile } = await vite.ssrLoadModule("/src/components/ServiceTile.tsx"));
});

test.after(async () => {
  await vite?.close();
});

const services = Array.from({ length: 6 }, (_, index) => ({
  id: `service-${index + 1}`,
  name: `Service ${index + 1}`,
  url: `https://service-${index + 1}.example.com`,
  group: "games",
  description: `Description ${index + 1}`,
  iconText: `S${index + 1}`,
  status: "online",
  tags: [],
}));

const secondaryServices = Array.from({ length: 5 }, (_, index) => ({
  ...services[index],
  id: `tool-${index + 1}`,
  name: `Tool ${index + 1}`,
  group: "tools",
}));

const tertiaryServices = Array.from({ length: 5 }, (_, index) => ({
  ...services[index],
  id: `utility-${index + 1}`,
  name: `Utility ${index + 1}`,
  group: "utilities",
}));

function renderCollection(grouped) {
  return renderToStaticMarkup(
    React.createElement(
      LanguageProvider,
      null,
      React.createElement(ServiceCollection, {
        title: "All services",
        groups: [
          { key: "games", services },
          { key: "tools", services: secondaryServices },
          { key: "utilities", services: tertiaryServices },
        ],
        grouped,
        editMode: false,
        serviceDragEnabled: false,
        onEdit() {},
        onDelete() {},
        onOpen() {},
        onReorderServices() {},
      }),
    ),
  );
}

test("keeps one normal-flow grouped tree in source order during SSR", () => {
  const markup = renderCollection(true);

  assert.match(markup, /class="service-group-layout"/);
  assert.match(markup, /class="service-group-collection"/);
  assert.equal((markup.match(/class="service-group-panel [^"]*"/g) ?? []).length, 3);
  assert.ok(markup.indexOf(">games<") < markup.indexOf(">tools<"));
  assert.ok(markup.indexOf(">tools<") < markup.indexOf(">utilities<"));
  assert.equal((markup.match(/data-slot="card"/g) ?? []).length, 16);
  assert.doesNotMatch(markup, /data-packed="true"/);
  assert.doesNotMatch(markup, /style="[^"]*(?:left|top|width|height):/);
});

test("omits empty grouped panels without duplicating visible services", () => {
  const markup = renderToStaticMarkup(
    React.createElement(
      LanguageProvider,
      null,
      React.createElement(ServiceCollection, {
        title: "All services",
        groups: [
          { key: "empty", services: [] },
          { key: "games", services },
        ],
        grouped: true,
        editMode: false,
        serviceDragEnabled: false,
        onEdit() {},
        onDelete() {},
        onOpen() {},
        onReorderServices() {},
      }),
    ),
  );

  assert.equal((markup.match(/class="service-group-panel [^"]*"/g) ?? []).length, 1);
  assert.doesNotMatch(markup, /data-group-key="empty"/);
  assert.match(markup, /data-group-key="games"/);
  assert.equal((markup.match(/data-slot="card"/g) ?? []).length, services.length);
  assert.equal((markup.match(/href="https:\/\/service-1\.example\.com"/g) ?? []).length, 1);
});

test("skips the measured grouped layout when every group is empty", () => {
  const markup = renderToStaticMarkup(
    React.createElement(
      LanguageProvider,
      null,
      React.createElement(ServiceCollection, {
        title: "All services",
        groups: [
          { key: "empty-a", services: [] },
          { key: "empty-b", services: [] },
        ],
        grouped: true,
        editMode: false,
        serviceDragEnabled: false,
        onEdit() {},
        onDelete() {},
        onOpen() {},
        onReorderServices() {},
      }),
    ),
  );

  assert.equal(markup, "");
});

test("exposes the measured grouped grid column presentation contract", () => {
  const markup = renderToStaticMarkup(
    React.createElement(
      LanguageProvider,
      null,
      React.createElement(ServiceGrid, {
        title: "Games",
        services,
        columns: 3,
      }),
    ),
  );

  assert.match(markup, /class="service-launcher-grid service-group-grid [^"]*"/);
  assert.match(markup, /data-service-columns="3"/);
  assert.match(markup, /style="--service-group-columns:3"/);
});

test("keeps the ungrouped service grid outside grouped presentation", () => {
  const markup = renderCollection(false);

  assert.doesNotMatch(markup, /service-group-(?:layout|collection|panel|grid)/);
  assert.doesNotMatch(markup, /data-service-columns/);
  assert.doesNotMatch(markup, /style="[^"]*width:/);
  assert.match(markup, /class="service-launcher-grid [^"]*"/);
  assert.equal((markup.match(/data-slot="card"/g) ?? []).length, 16);
});

test("keeps compact tile copy readable on narrow grouped cards", () => {
  const markup = renderToStaticMarkup(
    React.createElement(
      LanguageProvider,
      null,
      React.createElement(ServiceTile, {
        service: {
          ...services[0],
          name: "wechat web",
          description: "wechat web \u5c40\u57df\u7f51\u8bbf\u95ee",
        },
      }),
    ),
  );

  assert.match(markup, /truncate text-\[13px\] font-semibold/);
  assert.match(markup, /mt-1 line-clamp-2 break-words text-\[10px\] leading-3/);
  assert.doesNotMatch(markup, /mt-1 truncate text-/);
  assert.match(markup, />wechat web \u5c40\u57df\u7f51\u8bbf\u95ee</);
});

test("keeps the measured packing CSS contract without fixed panel geometry", () => {
  assert.match(
    styles,
    /\.service-group-collection \{[^}]*display: flex;[^}]*flex-wrap: wrap;[^}]*align-items: flex-start;[^}]*gap: 1rem;[^}]*position: relative;[^}]*width: 100%;/s,
  );
  assert.match(
    styles,
    /\.service-group-collection\[data-packed="true"\] \{[^}]*display: block;/s,
  );
  assert.match(
    styles,
    /\.service-group-collection\[data-packed="true"\] > \.service-group-panel \{[^}]*position: absolute;/s,
  );
  assert.match(
    styles,
    /\.service-group-panel \{[^}]*height: auto;[^}]*padding: 0\.75rem;[^}]*border:/s,
  );
  assert.match(
    styles,
    /\.service-launcher-grid\.service-group-grid \{[^}]*grid-template-columns: repeat\(var\(--service-group-columns\), minmax\(0, 1fr\)\);[^}]*gap: 0\.75rem;/s,
  );
  assert.match(
    styles,
    /\.service-launcher-grid\.service-group-grid \.service-tile-actions \{[^}]*max-width: calc\(100% - 1rem\);[^}]*flex-wrap: wrap;[^}]*justify-content: flex-end;/s,
  );
  assert.doesNotMatch(styles, /43\.375rem|87\.75rem/);
  assert.doesNotMatch(styles, /\.service-group-collection \{[^}]*align-items: stretch/s);
  assert.doesNotMatch(styles, /\.service-group-panel \{[^}]*height: 100%/s);
  assert.doesNotMatch(styles, /\.service-launcher-grid\.service-group-grid \{[^}]*repeat\(5,/s);
});
