#!/usr/bin/env bash
# Run one consumer against the output of generate.py in a fresh scratch directory.
set -euo pipefail
group=${1:?expected a toolchain group}
out=$(realpath "${2:?expected generated artifact directory}")
examples=$(realpath -m "${3:-.}")/Projects
here=$(cd "$(dirname "$0")" && pwd)
work=$(mktemp -d "${TMPDIR:-/tmp}/luban-codegen.XXXXXXXX")
trap 'cd / && rm -rf -- "$work"' EXIT
cd "$work"

case "$group" in
java)
    cp "$GSON_JAR" gson.jar
    for format in bin json; do
        if [[ $format == bin ]]; then
            loader='new luban.ByteBuf(Files.readAllBytes(Path.of(args[0], name + ".bytes")))'
        else
            loader='com.google.gson.JsonParser.parseString(Files.readString(Path.of(args[0], name + ".json")))'
        fi
        cat > Smoke.java <<JAVA
import cfg.Tables;
import java.nio.file.*;
public class Smoke {
    public static void main(String[] args) throws Exception {
        var tables = new Tables(name -> $loader);
        var table = tables.getTbItem();
        if (!table.get(1).name.equals("sword") || table.getDataList().size() != 2)
            throw new AssertionError("Unexpected rows");
        try { table.getDataList().clear(); throw new AssertionError(); }
        catch (UnsupportedOperationException expected) {}
        if (tables.getTbGlobal().getVersion() != 3 || tables.getTbScore().get(1).score != 200)
            throw new AssertionError("Unexpected singleton or list");
        try { tables.getTbScore().getDataList().clear(); throw new AssertionError(); }
        catch (UnsupportedOperationException expected) {}
        try { table.getDataMap().entrySet().iterator().next().setValue(null); throw new AssertionError(); }
        catch (UnsupportedOperationException expected) {}
    }
}
JAVA
        javac -cp gson.jar -d "$format" "$examples"/Java_bin/src/main/corelib/luban/*.java "$out/java-$format"/*.java Smoke.java
        java -cp "$PWD/$format:$PWD/gson.jar" Smoke "$out/core/$format"
    done
    ;;
node)
    cp -r "$out"/{typescript-*,javascript-*} .
    mkdir luban
    cp "$examples/TypeScript_NodeJs_Bin/luban/ByteBuf.ts" luban/
    cp "$here"/node/package*.json .
    npm ci --no-audit --no-fund
    cp "$examples/Javascript_NodeJs_bin/luban/ByteBuf.js" javascript-bin/ByteBuf.mjs
    cp "$here/node.mjs" .
    ts=(./node_modules/.bin/tsc --target es2017 --module commonjs --noImplicitAny --skipLibCheck --esModuleInterop)
    for format in bin json; do
        dest="typescript-$format"
        cp "$here/readonly.ts" "$dest/"
        "${ts[@]}" --rootDir . --outDir dist "$dest/schema.ts" "$dest/readonly.ts"
        node node.mjs "$format" "$out"
    done
    mkdir node_modules/pb
    ./node_modules/.bin/pbjs -t static-module -w commonjs -o node_modules/pb/index.js "$out/protobuf3/schema.proto"
    ./node_modules/.bin/pbts -o node_modules/pb/index.d.ts node_modules/pb/index.js
    "${ts[@]}" --outDir dist/pb typescript-protobuf/schema.ts
    node -e 'const fs = require("fs"); const t = new (require("./dist/pb/schema").Tables)(() => fs.readFileSync(process.argv[1])); if (t.TbItem.dataList[0].name !== "sword") process.exit(1)' "$out/protobuf3-bin/tbitem.bytes"
    ;;
go)
    cp "$examples/Go_bin/go.mod" .
    cp -r "$examples/Go_bin/luban" .
    cp -r "$out"/go-* .
    cp "$here/go.go" main.go
    go run . "$out"
    ;;
rust)
    cp -r "$out"/rust-* .
    mkdir runtime
    cp -r "$examples/Rust_bin/luban_lib" runtime/
    for format in bin json; do
        crate="rust-$format/cfg"
        mkdir "$crate/tests"
        if [[ $format == bin ]]; then
            loader='cfg::TbItem::new(&mut luban_lib::ByteBuf::new(std::fs::read(data).unwrap()))'
            data="$out/bin/tbitem.bytes"
        else
            loader='cfg::TbItem::new(&serde_json::from_slice(&std::fs::read(data).unwrap()).unwrap())'
            data="$out/json/tbitem.json"
        fi
        cat > "$crate/tests/load.rs" <<RS
#[test]
fn load_exported_rows() {
    let data = std::env::var("LUBAN_DATA").unwrap();
    let table = $loader.unwrap();
    assert_eq!(table.get(&1).unwrap().name, "sword");
    assert_eq!(table.data_list.len(), 2);
}
RS
        LUBAN_DATA="$data" cargo test --manifest-path "$crate/Cargo.toml" --test load
    done
    ;;
cpp)
    for model in rawptr sharedptr; do
        runtime="$examples/Cpp_${model}_bin/luban"
        code="$out/cpp-$model-bin"
        # The example runtime's CommonMacros.h uses std::shared_ptr.
        clang++ -std=c++17 -include memory -I"$runtime" -I"$code" "$code"/*.cpp "$runtime/ByteBuf.cpp" "$here/cpp.cpp" -o smoke
        ./smoke "$out/bin/tbitem.bytes"
    done
    ;;
formats)
    for version in 2 3; do
        schema="$out/protobuf$version"
        protoc -I "$schema" --decode=cfg.TbItem schema.proto < "$out/protobuf$version-bin/tbitem.bytes" > decoded.txt
        grep -Fq 'name: "sword"' decoded.txt
        # Compile and exercise the generated C# loader with the actual protoc classes.
        dest="cs-protobuf$version"
        mkdir "$dest"
        protoc -I "$schema" --csharp_out="$dest" schema.proto
        cp "$out/$dest/Tables.cs" "$here/ProtobufSmoke.csproj" "$here/Program.cs" "$dest/"
        dotnet run --project "$dest/ProtobufSmoke.csproj" -- "$out/protobuf$version-bin"
    done
    cp "$out/flatbuffers-json/tbitem.json" expected.json
    flatc -b "$out/flatbuffers/schema.fbs" "$out/flatbuffers-json/tbitem.json"
    flatc -t --strict-json --raw-binary "$out/flatbuffers/schema.fbs" -- tbitem.bin
    python3 -c 'import json; assert json.load(open("tbitem.json")) == json.load(open("expected.json", encoding="utf-8-sig"))'
    ;;
scripts)
    cp "$out/python-json/schema.py" .
    python3 -c 'import sys,json,schema; t=schema.cfg_Tables(lambda name:json.load(open(sys.argv[1]+"/"+name+".json",encoding="utf-8-sig"))); assert t.TbItem.get(1).name=="sword"' "$out/json"
    php -r 'require $argv[1]; $t = new cfg\Tables(fn($name) => json_decode(file_get_contents($argv[2]."/".$name.".json"), true, 512, JSON_THROW_ON_ERROR)); exit($t->getTbItem()->get(1)->name === "sword" ? 0 : 1);' "$out/php-json/schema.php" "$out/json"
    cp "$out/lua-lua/schema.lua" schema.lua
    cp "$out/lua/tbitem.lua" .
    cp "$out/lua-bin/schema.lua" bin.lua
    lua -e 'local s=dofile("schema.lua"); assert(s.tables[1].name=="TbItem"); assert(dofile("tbitem.lua")[1].name=="sword")'
    lua -e 'assert(type(dofile("bin.lua").InitTypes({}).beans.Item._deserialize)=="function")'
    ;;
dart)
    cp "$here/dart.dart" .
    dart compile exe dart.dart -o smoke
    ./smoke "$out/json/tbitem.json"
    ;;
*) echo "Unknown toolchain: $group" >&2; exit 2 ;;
esac
