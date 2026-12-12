using System.IO;

var tables = new Cfg.Tables(name => File.ReadAllBytes(Path.Combine(args[0], name + ".bytes")));
if (tables.TbItem.DataList.Count != 2 || tables.TbItem.DataList[0].Name != "sword")
{
    throw new InvalidDataException("Unexpected protobuf rows");
}
