import 'dart:io';

import 'package:flutter/material.dart';
import 'package:flutter/services.dart';
import 'package:path/path.dart' as p;

import '../../core/localization.dart';
import '../../core/models.dart';
import '../../core/settings.dart';
import '../../core/storage.dart';
import '../../engine/source_manager.dart';
import '../../images/image_format.dart';
import '../../images/park_image.dart';
import '../settings/settings_rows.dart';
import 'common.dart';

Future<void> chooseThumbnailSize(BuildContext context) async {
  final s = AppSettings.instance;
  final v = await chooseSetting<int>(context, tr('每行封面数'), {
    0: tr('自动'),
    2: '2',
    3: '3',
    4: '4',
  }, s.gridColumns);
  if (v != null) s.gridColumns = v;
}

Future<void> copyCovers(BuildContext context, List<WorkItem> items) async {
  final works = items.where((w) => w.cover.startsWith('https://')).toList();
  if (works.isEmpty) {
    ScaffoldMessenger.of(context)
        .showSnackBar(SnackBar(content: Text(tr('暂无内容'))));
    return;
  }
  final manager = SourceManager.instance;
  final originals = works.every(
    (w) =>
        w.pages == 1 &&
        manager.manifest(w.source)?.category == SourceCategory.illustration,
  );
  await chooseImages(
    context,
    works.length,
    works: works,
    canOriginal: originals,
    read: (i, original) async {
      final w = works[i];
      if (!original) return ParkImage.url(w.source, w.cover).displayBytes();
      final pages = (await manager.chapter(w.source, w.id, '_')).pages;
      if (pages.length != 1) throw const FormatException();
      return ParkImage.page(
        w.source,
        w.id,
        '_',
        0,
        pages.single,
      ).displayBytes();
    },
  );
}

Future<void> chooseImages(
  BuildContext context,
  int length, {
  List<WorkItem>? works,
  int? initial,
  bool canOriginal = false,
  required Future<Uint8List> Function(int index, bool original) read,
}) async {
  final selected = <int>{
    if (initial != null && initial >= 0 && initial < length) initial,
  };
  var busy = false, original = canOriginal, message = '';
  await showDialog<void>(
    context: context,
    builder: (ctx) => StatefulBuilder(
      builder: (ctx, refresh) {
        Future<void> copy() async {
          if (busy || selected.isEmpty) return;
          refresh(() {
            busy = true;
            message = '';
          });
          final files = <File>[];
          bool placed = false;
          try {
            final dir = await Directory(
              p.join(AppPaths.cache.path, 'clipboard'),
            ).create(recursive: true);
            final indexes = selected.toList()..sort();
            for (final (n, i) in indexes.indexed) {
              if (!ctx.mounted || !context.mounted) return;
              refresh(
                () => message = '${tr('加载中…')} ${n + 1} / ${indexes.length}',
              );
              try {
                final bytes = await read(i, original);
                final ext = imageExtension(bytes);
                final file = File(
                  p.join(
                    dir.path,
                    '${DateTime.now().microsecondsSinceEpoch}${n.toString().padLeft(4, '0')}$ext',
                  ),
                );
                await file.writeAsBytes(bytes, flush: true);
                files.add(file);
              } catch (_) {
                continue;
              }
            }
            if (files.isEmpty) throw const FormatException();
            if (!ctx.mounted || !context.mounted) return;
            await const MethodChannel('hentai_park/platform')
                .invokeMethod<void>(
                  'copyImages',
                  files.map((f) => p.basename(f.path)).toList(),
                );
            placed = true;
            message = tr('已复制 {count} 张图片', {'count': files.length});
            if (files.length != indexes.length) {
              message +=
                  ' · ${tr('{count} 张失败', {'count': indexes.length - files.length})}';
            }
          } catch (_) {
            message = tr('复制失败，请重试');
          } finally {
            if (!placed) {
              for (final file in files) {
                try {
                  await file.delete();
                } catch (_) {}
              }
            }
            if (ctx.mounted) refresh(() => busy = false);
          }
        }

        return AlertDialog(
          title: Text(tr('批量复制')),
          content: SizedBox(
            width: 420,
            height: MediaQuery.sizeOf(ctx).height * .48,
            child: Column(
              children: [
                Wrap(
                  crossAxisAlignment: WrapCrossAlignment.center,
                  children: [
                    TextButton(
                      onPressed: busy
                          ? null
                          : () => refresh(() {
                              if (selected.length == length) {
                                selected.clear();
                              } else {
                                selected.addAll(
                                  List.generate(length, (i) => i),
                                );
                              }
                            }),
                      child: Text(
                        tr(selected.length == length ? '取消全选' : '全选'),
                      ),
                    ),
                    Text(tr('已选择 {value0} 项', {'value0': selected.length})),
                  ],
                ),
                if (canOriginal)
                  CheckboxListTile(
                    dense: true,
                    title: Text(tr('复制原图')),
                    value: original,
                    onChanged: busy
                        ? null
                        : (v) => refresh(() => original = v == true),
                  ),
                Expanded(
                  child: ListView.builder(
                    itemCount: length,
                    itemBuilder: (context, i) {
                      final work = works?[i];
                      return CheckboxListTile(
                        secondary: work == null
                            ? null
                            : SizedBox(
                                width: 44,
                                height: 54,
                                child: CoverImage(
                                  source: work.source,
                                  url: work.cover,
                                  sourceBlurred:
                                      work.json['coverBlurred'] == true,
                                ),
                              ),
                        title: Text(
                          work?.title ?? tr('第 {value0} 页', {'value0': i + 1}),
                          maxLines: 2,
                          overflow: TextOverflow.ellipsis,
                        ),
                        value: selected.contains(i),
                        onChanged: busy
                            ? null
                            : (v) => refresh(() {
                                if (v == true) {
                                  selected.add(i);
                                } else {
                                  selected.remove(i);
                                }
                              }),
                      );
                    },
                  ),
                ),
                if (message.isNotEmpty) Text(message),
              ],
            ),
          ),
          actions: [
            TextButton(
              onPressed: () => Navigator.pop(ctx),
              child: Text(tr(busy ? '取消' : '关闭')),
            ),
            FilledButton(
              onPressed: busy || selected.isEmpty ? null : copy,
              child: Text(
                tr(
                  works == null
                      ? '复制图片'
                      : original
                      ? '复制原图'
                      : '复制封面',
                ),
              ),
            ),
          ],
        );
      },
    ),
  );
}
