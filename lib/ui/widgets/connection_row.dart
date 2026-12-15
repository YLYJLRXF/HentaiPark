import 'package:flutter/material.dart';

import '../../core/localization.dart';
import '../../core/settings.dart';
import '../../engine/connection_setup.dart';
import '../../engine/platform_bridge.dart';
import '../kit/kit.dart';
import '../theme.dart';

class ConnectionRow extends StatelessWidget {
  const ConnectionRow({super.key});

  @override
  Widget build(BuildContext context) {
    final settings = AppSettings.instance;
    return ListenableBuilder(
      listenable: settings.watch(const {'proxy'}),
      builder: (context, _) => ListRow(
        title: tr('HTTP 代理'),
        subtitle: settings.proxy.isEmpty
            ? tr('未设置（使用系统网络 / VPN）')
            : normalizeProxyEndpoint(settings.proxy) ?? tr('手动设置'),
        subtitleMaxLines: 4,
        trailing: const Icon(Icons.chevron_right_rounded),
        onTap: () async {
          final value = await showDialog<String>(
            context: context,
            builder: (_) => ConnectionDialog(initial: settings.proxy),
          );
          if (value == null) return;
          settings.proxy = value;
          await PlatformBridge.bindSettings();
          if (value.isNotEmpty &&
              context.mounted &&
              PlatformBridge.webViewProxySupported != true) {
            context.toast(
              tr('已保存。登录页未能应用代理，请更新 Android System WebView 或使用 VPN。'),
            );
          }
        },
      ),
    );
  }
}

class ConnectionDialog extends StatefulWidget {
  const ConnectionDialog({super.key, required this.initial});
  final String initial;

  @override
  State<ConnectionDialog> createState() => _ConnectionDialogState();
}

class _ConnectionDialogState extends State<ConnectionDialog>
    with WidgetsBindingObserver {
  String? _mode;
  int _generation = 0;

  @override
  void initState() {
    super.initState();
    WidgetsBinding.instance.addObserver(this);
    _detect();
  }

  @override
  void didChangeAppLifecycleState(AppLifecycleState state) {
    if (state == AppLifecycleState.resumed && !_busy) {
      _notice = null;
      _detect();
    }
  }

  Future<void> _detect({bool importProxy = false}) async {
    final generation = ++_generation;
    if (importProxy) {
      setState(() {
        _busy = true;
        _notice = null;
      });
    }
    final mode = await PlatformBridge.appNetworkMode();
    final raw = importProxy && mode != 'vpn' && mode != 'offline'
        ? await PlatformBridge.systemHttpProxy()
        : null;
    if (!mounted || generation != _generation) return;
    setState(() {
      _mode = mode;
      if (!importProxy) return;
      _busy = false;
      if (mode == 'vpn' || mode == 'offline') {
        _notice = _networkHint;
        return;
      }
      final address = normalizeProxyEndpoint(raw ?? '');
      if (address == null || address.isEmpty) {
        _notice = tr('没有可直接使用的固定代理。使用 VPN 时请留空。');
      } else {
        _input.text = address;
        _notice = tr('已读取 HTTP 代理，保存后生效。');
      }
    });
  }

  String get _networkHint => switch (_mode) {
    'vpn' =>
      _input.text.trim().isEmpty
          ? tr('本应用已检测到 VPN。无需填写端口，点保存即可。')
          : tr('检测到 VPN，但仍填有手动代理。可切换到手机网络。'),
    'offline' => tr('当前没有可用网络，请检查手机连接。'),
    'network' => tr('本应用未检测到 VPN。若已开启 Clash，请检查分应用设置。'),
    _ => tr('未设置（使用系统网络 / VPN）'),
  };

  late final _input = TextEditingController(
    text: normalizeProxyEndpoint(widget.initial) ?? '',
  );
  String? _notice;
  bool _busy = false;

  @override
  void dispose() {
    WidgetsBinding.instance.removeObserver(this);
    _input.dispose();
    super.dispose();
  }

  Future<void> _submit({required bool test}) async {
    final value = normalizeProxyEndpoint(_input.text);
    if (value == null) {
      setState(() => _notice = tr('代理地址格式无效，请填写主机:端口'));
      return;
    }
    if (!test) {
      Navigator.pop(context, value);
      return;
    }
    setState(() {
      _busy = true;
      _notice = null;
    });
    final mode = await PlatformBridge.appNetworkMode();
    final success = await checkConnection(value);
    if (!mounted) return;
    setState(() {
      _busy = false;
      _mode = mode;
      _notice = success
          ? tr('测试页可达。各站点可能仍需登录或验证。')
          : tr('测试失败，请检查网络、代理端口或 VPN。');
    });
  }

  @override
  Widget build(BuildContext context) => AlertDialog(
    scrollable: true,
    title: Text(tr('HTTP 代理')),
    content: Column(
      crossAxisAlignment: CrossAxisAlignment.stretch,
      mainAxisSize: MainAxisSize.min,
      children: [
        if (_mode != null)
          Semantics(
            liveRegion: true,
            child: Text(_networkHint, style: context.text.titleSmall),
          ),
        if (_input.text.isNotEmpty)
          TextButton.icon(
            icon: const Icon(Icons.vpn_lock_outlined),
            onPressed: _busy
                ? null
                : () => setState(() {
                    _input.clear();
                    _notice = null;
                  }),
            label: Text(tr('使用手机网络 / VPN')),
          ),
        const SizedBox(height: Gap.s),
        Text(
          tr('使用 VPN 请留空。本机代理只填端口，其他设备填主机:端口。仅支持无密码 HTTP 代理。'),
          style: context.text.bodySmall,
        ),
        const SizedBox(height: Gap.m),
        TextField(
          controller: _input,
          readOnly: _busy,
          autocorrect: false,
          enableSuggestions: false,
          textDirection: TextDirection.ltr,
          keyboardType: TextInputType.url,
          onChanged: (_) => setState(() => _notice = null),
          decoration: InputDecoration(
            labelText: tr('HTTP 代理'),
            hintText: '127.0.0.1:7890',
            suffixIcon: IconButton(
              icon: const Icon(Icons.clear_rounded),
              tooltip: tr('清空'),
              onPressed: _busy
                  ? null
                  : () => setState(() {
                      _input.clear();
                      _notice = null;
                    }),
            ),
          ),
        ),
        TextButton(
          onPressed: _busy ? null : () => _detect(importProxy: true),
          child: Text(tr('检测 VPN / 读取 HTTP 代理')),
        ),
        Text(
          tr('仅在点击测试时连接 www.microsoft.com，不发送站点登录信息。'),
          style: context.text.bodySmall,
        ),
        if (_busy) const LinearProgressIndicator(),
        if (_notice != null)
          Semantics(
            liveRegion: true,
            child: Text(
              _notice!,
              style: context.text.bodyMedium?.copyWith(
                color: context.colors.primary,
              ),
            ),
          ),
      ],
    ),
    actions: [
      TextButton(
        onPressed: () => Navigator.pop(context),
        child: Text(tr('取消')),
      ),
      TextButton(
        onPressed: _busy ? null : () => _submit(test: true),
        child: Text(tr('测试连接')),
      ),
      FilledButton(
        onPressed: _busy ? null : () => _submit(test: false),
        child: Text(tr('保存')),
      ),
    ],
  );
}
