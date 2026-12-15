import 'dart:io';

import 'network_client.dart';

/// Empty selects the device network. A bare port is a phone-local HTTP proxy.
String? normalizeProxyEndpoint(String input) {
  final text = input.trim();
  if (text.isEmpty) return '';
  final endpoint = RegExp(r'^\d+$').hasMatch(text) ? '127.0.0.1:$text' : text;
  final match = RegExp(
    r'^(?:http://)?(\[[a-f0-9:.]+\]|[a-z0-9.-]+):(\d{1,5})/?$',
    caseSensitive: false,
  ).firstMatch(endpoint);
  if (match == null) return null;
  final port = int.parse(match[2]!);
  if (port < 1 || port > 65535) return null;
  final host = match[1]!.toLowerCase();
  if (host.startsWith('[')) {
    final addr = InternetAddress.tryParse(host.substring(1, host.length - 1));
    if (addr?.type != InternetAddressType.IPv6) return null;
  } else if (RegExp(r'^[0-9.]+$').hasMatch(host)) {
    if (host.split('.').length != 4 || InternetAddress.tryParse(host) == null) {
      return null;
    }
  } else if (host.length > 253 ||
      host
          .split('.')
          .any(
            (part) =>
                part.isEmpty ||
                part.length > 63 ||
                part.startsWith('-') ||
                part.endsWith('-'),
          )) {
    return null;
  }
  return '$host:$port';
}

/// User-initiated reachability check, independent of site sessions and cookies.
Future<bool> checkConnection(String proxy) async {
  final client = createHttpClient(proxy: proxy);
  try {
    final request = await client
        .headUrl(Uri.https('www.microsoft.com', '/'))
        .timeout(const Duration(seconds: 8));
    request.followRedirects = false;
    final response = await request.close().timeout(const Duration(seconds: 8));
    return response.statusCode >= 200 && response.statusCode < 400;
  } catch (_) {
    return false;
  } finally {
    client.close(force: true);
  }
}
