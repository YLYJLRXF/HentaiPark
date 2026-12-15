import 'dart:io';

import '../core/models.dart';

/// Keep native and in-app browser plugin calls on the same 429 timer.
/// Media transfers and other sources have separate request policies.
class SourceRateLimit {
  SourceRateLimit({DateTime Function()? clock}) : _now = clock ?? DateTime.now;

  final DateTime Function() _now;
  final _until = <(String, String), DateTime>{};

  DateTime _retryTime(String? header, DateTime now) {
    final text = header?.trim() ?? '';
    if (RegExp(r'^\d+$').hasMatch(text)) {
      final seconds = int.tryParse(text);
      if (seconds != null && seconds > 0 && seconds <= 2147483647) {
        return now.add(Duration(seconds: seconds));
      }
    } else if (text.isNotEmpty) {
      try {
        final date = HttpDate.parse(text);
        if (date.isAfter(now)) return date;
      } on Exception {
        // Malformed or missing values use the same default as the desktop app.
      }
    }
    return now.add(const Duration(minutes: 1));
  }

  Never record(String source, String host, String? header) {
    final now = _now();
    final key = (source, host);
    _until.removeWhere((_, time) => !time.isAfter(now));
    final proposed = _retryTime(header, now);
    final existing = _until[key];
    final until = existing != null && existing.isAfter(proposed)
        ? existing
        : proposed;
    _until[key] = until;
    _limited(until.difference(now));
  }

  void check(String source, String host) {
    final key = (source, host);
    final until = _until[key];
    if (until == null) return;
    final left = until.difference(_now());
    if (left > Duration.zero) _limited(left);
    _until.remove(key);
  }

  Never _limited(Duration left) => throw SourceError(
    'HTTP',
    '请求过于频繁，请在 {seconds} 秒后重试。',
    params: {'seconds': (left.inMicroseconds + 999999) ~/ 1000000},
    status: 429,
  );
}
