import assert from "node:assert/strict";
import fs from "node:fs";
import path from "node:path";
import { pathToFileURL } from "node:url";

const [format, output] = process.argv.slice(2);
for (const language of ["javascript", "typescript"]) {
    const javascript = language === "javascript";
    const folder = javascript ? `javascript-${format}` : `dist/typescript-${format}`;
    if (javascript) fs.writeFileSync(path.join(folder, "package.json"), '{"type":"module"}');
    const { Tables } = await import(pathToFileURL(path.resolve(folder, "schema.js")));
    const data = javascript ? output : path.join(output, "core");
    let load = name => JSON.parse(fs.readFileSync(path.join(data, "json", name + ".json"), "utf8"));
    if (format === "bin") {
        const module = await import(javascript ? "./javascript-bin/ByteBuf.mjs" : "./dist/luban/ByteBuf.js");
        const ByteBuf = javascript ? module.default : module.default.default;
        load = name => new ByteBuf(fs.readFileSync(path.join(data, "bin", name + ".bytes")));
    }
    const tables = new Tables(load);
    const table = tables.TbItem;
    assert.equal(table.get(1).name, "sword");
    assert.equal(table.getDataList().length, 2);
    if (!javascript) {
        assert.equal(tables.TbScore.get(1, 2).score, 200);
        assert.throws(() => tables.TbScore.getDataList().pop(), TypeError);
        assert.throws(() => table.getDataList().pop(), TypeError);
        table.getDataMap().forEach((row, key, map) => {
            assert.equal(row, table.get(key));
            assert.throws(() => map.clear(), TypeError);
        });
    }
}
