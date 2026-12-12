#include "schema.h"

int main(int argc, char** argv) {
    cfg::Tables tables;
    if (argc != 2 || !tables.load([&](luban::ByteBuf& buf, const luban::String& name) {
        return name == "tbitem" && buf.loadFromFile(argv[1]);
    })) return 1;
    const auto item = tables.TbItem.get(1);
    return item && item->name == "sword" && tables.TbItem.getDataList().size() == 2 ? 0 : 1;
}
