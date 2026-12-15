import 'dart:io';

import 'package:path/path.dart' as p;

const pageExtensions = {
  '.jpg',
  '.jpeg',
  '.png',
  '.webp',
  '.gif',
  '.avif',
  '.bmp',
  '.heic',
  '.heif',
};

String imageExtension(List<int> b) {
  final h = String.fromCharCodes(b, 0, b.length < 64 ? b.length : 64);
  if (h.startsWith('\xff\xd8\xff')) return '.jpg';
  if (h.startsWith('\x89PNG\r\n\x1a\n')) return '.png';
  if (h.startsWith('GIF87a') || h.startsWith('GIF89a')) return '.gif';
  if (h.length >= 12 && h.startsWith('RIFF') && h.startsWith('WEBP', 8)) {
    return '.webp';
  }
  if (h.startsWith('BM')) return '.bmp';
  if (h.length >= 12 && h.startsWith('ftyp', 4)) {
    final brand = h.substring(8, 12);
    if (const {'avif', 'avis'}.contains(brand)) return '.avif';
    if (const {'heic', 'heix', 'hevc', 'hevx'}.contains(brand)) return '.heic';
    if (brand == 'mif1' || brand == 'msf1') {
      final size = (b[0] << 24) | (b[1] << 16) | (b[2] << 8) | b[3];
      for (var i = 16; i + 4 <= h.length && i + 4 <= size; i += 4) {
        if (h.startsWith('avif', i) || h.startsWith('avis', i)) return '.avif';
      }
      return '.heif';
    }
  }
  throw const FormatException('Unsupported image');
}

String pageStem(int index) => (index + 1).toString().padLeft(4, '0');

Future<Map<String, String>> existingPages(Directory dir) async {
  final pages = <String, String>{};
  await for (final file in dir.list(followLinks: false)) {
    if (file is! File) continue;
    final ext = p.extension(file.path);
    final stem = p.basenameWithoutExtension(file.path);
    if (!RegExp(r'^\d{4,}$').hasMatch(stem)) continue;
    if (pageExtensions.contains(ext) ||
        (ext == '.img' && !pages.containsKey(stem))) {
      pages[stem] = p.basename(file.path);
    }
  }
  return pages;
}
