import { readFile } from "node:fs/promises";
import { stripTypeScriptTypes } from "node:module";

export async function loadTypeScriptModule(relativePath) {
  const source = await readFile(new URL(relativePath, import.meta.url), "utf8");
  const outputText = stripTypeScriptTypes(source, {
    mode: "transform",
    sourceMap: false,
  });

  return import(`data:text/javascript;base64,${Buffer.from(outputText).toString("base64")}`);
}
