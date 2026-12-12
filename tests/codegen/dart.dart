import 'dart:convert';
import 'dart:io';
import '/gen/Tables.dart';

Future<void> main(List<String> args) async {
  final tables = Tables((name) async => jsonDecode(await File(args.single).readAsString()));
  await tables.waitLoad();
  if (tables.tbItem?.getOrDefault(1)?.name != 'sword') {
    throw StateError('Unexpected item');
  }
}
