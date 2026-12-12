package main

import (
	"encoding/json"
	"os"
	"path/filepath"

	binary "demo/go-bin"
	text "demo/go-json"
	"demo/luban"
)

func main() {
	root := os.Args[1]
	binTables, err := binary.NewTables(func(name string) (*luban.ByteBuf, error) {
		data, err := os.ReadFile(filepath.Join(root, "bin", name+".bytes"))
		if err != nil {
			return nil, err
		}
		return luban.WrapByteBuf(data), nil
	})
	if err != nil {
		panic(err)
	}
	jsonTables, err := text.NewTables(func(name string) ([]map[string]interface{}, error) {
		data, err := os.ReadFile(filepath.Join(root, "json", name+".json"))
		if err != nil {
			return nil, err
		}
		var rows []map[string]interface{}
		err = json.Unmarshal(data, &rows)
		return rows, err
	})
	if err != nil {
		panic(err)
	}
	if binTables.TbItem.Get(1).Name != "sword" || jsonTables.TbItem.Get(2).Price != 80 {
		panic("unexpected item")
	}
}
