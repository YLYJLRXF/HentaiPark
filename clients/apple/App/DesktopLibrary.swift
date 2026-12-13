#if os(macOS)
import AppKit
import ParkCore
import SwiftUI

extension View {
  @ViewBuilder func hidingSidebarToggle() -> some View {
    if #available(macOS 15.0, *) {
      toolbar(removing: .sidebarToggle)
        .toolbar(removing: .title)
    } else if #available(macOS 14.0, *) {
      toolbar(removing: .sidebarToggle)
    } else {
      self
    }
  }
}

struct DesktopSearchField: View {
  let placeholder: String
  @Binding var text: String
  var submitTitle: String? = nil
  var compact = false
  var queryFocus: FocusState<Bool>.Binding? = nil
  var onSubmit: (() -> Void)? = nil
  @FocusState private var focused: Bool

  private var hasFocus: Bool { queryFocus?.wrappedValue ?? focused }

  var body: some View {
    HStack(spacing: 8) {
      Image(systemName: "magnifyingglass")
        .font(.system(size: compact ? 12 : 14, weight: .medium))
        .foregroundStyle(hasFocus ? Color.accentColor : .secondary)
      TextField(placeholder, text: $text)
        .textFieldStyle(.plain)
        .font(.system(size: compact ? 12 : 14))
        .focused(queryFocus ?? $focused)
        .onSubmit { onSubmit?() }
      if !text.isEmpty {
        Button {
          text = ""
        } label: {
          Image(systemName: "xmark.circle.fill")
            .font(.system(size: compact ? 11 : 13))
            .foregroundStyle(.tertiary)
        }
        .buttonStyle(.plain)
        .accessibilityLabel("清除")
      }
      if let submitTitle {
        Button(submitTitle) { onSubmit?() }
          .buttonStyle(.desktopPrimary)
          .controlSize(compact ? .small : .regular)
          .disabled(text.trimmingCharacters(in: .whitespacesAndNewlines).isEmpty)
      }
    }
    .padding(.horizontal, compact ? 10 : 15)
    .frame(height: compact ? 30 : 50)
    .background(
      RoundedRectangle(cornerRadius: compact ? 9 : 13, style: .continuous)
        .fill(Color.primary.opacity(hasFocus ? 0.07 : 0.045))
    )
    .overlay(
      RoundedRectangle(cornerRadius: compact ? 9 : 13, style: .continuous)
        .stroke(hasFocus ? Color.accentColor.opacity(0.45) : Color.primary.opacity(0.08), lineWidth: 1)
    )
    .animation(.easeOut(duration: 0.14), value: hasFocus)
  }
}

struct DesktopTextField: View {
  let placeholder: String
  @Binding var text: String
  @FocusState private var focused: Bool

  var body: some View {
    TextField(placeholder, text: $text)
      .textFieldStyle(.plain)
      .font(.system(size: 13))
      .focused($focused)
      .padding(.horizontal, 12)
      .frame(height: 38)
      .background(
        RoundedRectangle(cornerRadius: 10, style: .continuous)
          .fill(Color.primary.opacity(focused ? 0.07 : 0.045))
      )
      .overlay(
        RoundedRectangle(cornerRadius: 10, style: .continuous)
          .stroke(focused ? Color.accentColor.opacity(0.45) : Color.primary.opacity(0.08), lineWidth: 1)
      )
      .animation(.easeOut(duration: 0.14), value: focused)
  }
}

struct DesktopMenuOption: Identifiable, Equatable {
  let id: String
  let label: String
}

struct DesktopButtonStyle: ButtonStyle {
  enum Variant {
    case primary, secondary, ghost, destructive
  }

  var variant: Variant = .secondary

  func makeBody(configuration: Configuration) -> some View {
    configuration.label
      .font(.system(size: 12, weight: variant == .primary ? .semibold : .medium))
      .foregroundStyle(foreground)
      .padding(.horizontal, variant == .ghost ? 8 : 13)
      .frame(height: 30)
      .background(background, in: Capsule())
      .overlay(Capsule().stroke(border, lineWidth: 1))
      .contentShape(Capsule())
      .opacity(configuration.isPressed ? 0.72 : 1)
  }

  private var foreground: Color {
    switch variant {
    case .primary: return .accentColor
    case .destructive: return .red
    case .secondary, .ghost: return .primary
    }
  }

  private var background: Color {
    switch variant {
    case .primary: return Color.accentColor.opacity(0.14)
    case .destructive: return Color.red.opacity(0.1)
    case .secondary: return Color.primary.opacity(0.055)
    case .ghost: return .clear
    }
  }

  private var border: Color {
    switch variant {
    case .primary: return Color.accentColor.opacity(0.28)
    case .destructive: return Color.red.opacity(0.22)
    case .secondary: return Color.primary.opacity(0.075)
    case .ghost: return .clear
    }
  }
}

extension ButtonStyle where Self == DesktopButtonStyle {
  static var desktopPrimary: DesktopButtonStyle { DesktopButtonStyle(variant: .primary) }
  static var desktopSecondary: DesktopButtonStyle { DesktopButtonStyle(variant: .secondary) }
  static var desktopGhost: DesktopButtonStyle { DesktopButtonStyle(variant: .ghost) }
  static var desktopDestructive: DesktopButtonStyle { DesktopButtonStyle(variant: .destructive) }
}

struct DesktopCard<Content: View>: View {
  var padding: CGFloat = 18
  var radius: CGFloat = 16
  @ViewBuilder let content: () -> Content

  var body: some View {
    content()
      .padding(padding)
      .frame(maxWidth: .infinity, alignment: .leading)
      .background(
        RoundedRectangle(cornerRadius: radius, style: .continuous)
          .fill(Color(nsColor: .controlBackgroundColor))
      )
      .overlay(
        RoundedRectangle(cornerRadius: radius, style: .continuous)
          .stroke(Color.primary.opacity(0.07), lineWidth: 1)
      )
  }
}

struct DesktopSectionHeader: View {
  let title: String
  var detail: String? = nil
  var action: (() -> Void)? = nil
  var actionTitle = "查看全部"
  let tr: (String) -> String

  var body: some View {
    HStack(alignment: .firstTextBaseline, spacing: 8) {
      Text(tr(title))
        .font(.system(size: 18, weight: .semibold, design: .serif))
      if let detail {
        Text(detail)
          .font(.system(size: 11))
          .foregroundStyle(.secondary)
      }
      Spacer(minLength: 12)
      if let action {
        Button(tr(actionTitle), action: action)
          .buttonStyle(.desktopSecondary)
          .font(.system(size: 12))
      }
    }
  }
}

struct DesktopToggle: View {
  @Binding var isOn: Bool
  let tr: (String) -> String
  var label: String = ""
  var subtitle: String? = nil

  var body: some View {
    HStack(spacing: 14) {
      if !label.isEmpty {
        VStack(alignment: .leading, spacing: 3) {
          Text(tr(label))
            .font(.system(size: 13, weight: .medium))
          if let subtitle {
            Text(tr(subtitle))
              .font(.system(size: 11))
              .foregroundStyle(.secondary)
          }
        }
      }
      Spacer(minLength: 8)
      Button {
        isOn.toggle()
      } label: {
        Capsule()
          .fill(isOn ? Color.accentColor : Color.primary.opacity(0.16))
          .frame(width: 38, height: 22)
          .overlay(alignment: isOn ? .trailing : .leading) {
            Circle()
              .fill(.white)
              .shadow(color: .black.opacity(0.14), radius: 1.5, y: 1)
              .frame(width: 18, height: 18)
              .padding(2)
          }
      }
      .buttonStyle(.plain)
      .accessibilityLabel(tr(label))
      .accessibilityValue(tr(isOn ? "开启" : "关闭"))
    }
    .contentShape(Rectangle())
  }
}

struct DesktopStatusPill: View {
  let text: String
  var color: Color = .secondary

  var body: some View {
    Text(text)
      .font(.system(size: 10, weight: .medium))
      .foregroundStyle(color)
      .padding(.horizontal, 8)
      .frame(height: 20)
      .background(color.opacity(0.1), in: Capsule())
  }
}

struct DesktopEmptyState: View {
  let symbol: String
  let title: String
  var detail: String? = nil
  var actionTitle: String? = nil
  var action: (() -> Void)? = nil
  let tr: (String) -> String

  var body: some View {
    VStack(spacing: 10) {
      Image(systemName: symbol)
        .font(.system(size: 30, weight: .light))
        .foregroundStyle(.secondary)
      Text(tr(title))
        .font(.system(size: 15, weight: .semibold))
      if let detail {
        Text(tr(detail))
          .font(.system(size: 12))
          .foregroundStyle(.secondary)
          .multilineTextAlignment(.center)
      }
      if let actionTitle, let action {
        Button(tr(actionTitle), action: action)
          .buttonStyle(.desktopSecondary)
          .padding(.top, 4)
      }
    }
    .frame(maxWidth: .infinity)
    .padding(.vertical, 52)
    .background(
      RoundedRectangle(cornerRadius: 16, style: .continuous)
        .fill(Color(nsColor: .controlBackgroundColor))
    )
    .overlay(
      RoundedRectangle(cornerRadius: 16, style: .continuous)
        .stroke(Color.primary.opacity(0.07), lineWidth: 1)
    )
  }
}

struct DesktopMenuPicker: View {
  let title: String
  let value: String
  let options: [DesktopMenuOption]
  let choose: (String) -> Void
  @State private var open = false

  var body: some View {
    Button {
      open.toggle()
    } label: {
      HStack(spacing: 6) {
        if !title.isEmpty {
          Text(title)
            .foregroundStyle(.secondary)
        }
        if !value.isEmpty {
          Text(value)
            .fontWeight(.medium)
        }
        Image(systemName: "chevron.down")
          .font(.system(size: 8, weight: .bold))
          .foregroundStyle(.tertiary)
      }
      .font(.system(size: 12))
      .padding(.horizontal, 11)
      .frame(height: 30)
      .background(Color.primary.opacity(0.055), in: Capsule())
      .overlay(Capsule().stroke(Color.primary.opacity(0.08), lineWidth: 1))
      .contentShape(Capsule())
    }
    .buttonStyle(.plain)
    .popover(isPresented: $open, arrowEdge: .bottom) {
      VStack(alignment: .leading, spacing: 2) {
        Text(title)
          .font(.caption)
          .foregroundStyle(.secondary)
          .padding(.horizontal, 10)
          .padding(.bottom, 4)
        ForEach(options) { option in
          Button {
            choose(option.id)
            open = false
          } label: {
            HStack(spacing: 8) {
              Text(option.label)
                .font(.system(size: 12))
              Spacer(minLength: 12)
              if option.id == value {
                Image(systemName: "checkmark")
                  .font(.system(size: 10, weight: .bold))
                  .foregroundStyle(Color.accentColor)
              }
            }
            .foregroundStyle(.primary)
            .padding(.horizontal, 10)
            .frame(height: 30)
            .background(
              RoundedRectangle(cornerRadius: 8, style: .continuous)
                .fill(option.id == value ? Color.accentColor.opacity(0.12) : Color.clear)
            )
            .contentShape(Rectangle())
          }
          .buttonStyle(.plain)
        }
      }
      .padding(6)
      .frame(width: 210)
    }
    .disabled(options.isEmpty)
  }
}

struct DesktopNavigationItem: Identifiable {
  let id: String
  let label: String
  let symbol: String
  var badge: Int? = nil
}

struct DesktopSidebar: View {
  let tr: (String) -> String
  let selected: String
  let downloads: Int
  let updates: Int
  let incognito: Bool
  let busy: Bool
  let onSelect: (String) -> Void
  let onIncognito: (Bool) -> Void

  private var browse: [DesktopNavigationItem] {
    [
      DesktopNavigationItem(id: "discover", label: tr("发现"), symbol: "sparkles"),
      DesktopNavigationItem(id: "search", label: tr("搜索"), symbol: "magnifyingglass"),
      DesktopNavigationItem(id: "sites", label: tr("全部站点"), symbol: "square.grid.2x2"),
      DesktopNavigationItem(id: "rankings", label: tr("排行榜"), symbol: "chart.bar.xaxis")
    ]
  }

  private var library: [DesktopNavigationItem] {
    [
      DesktopNavigationItem(id: "favorites", label: tr("收藏"), symbol: "heart"),
      DesktopNavigationItem(id: "downloads", label: tr("下载"), symbol: "arrow.down.circle", badge: downloads),
      DesktopNavigationItem(id: "subscriptions", label: tr("订阅"), symbol: "bell", badge: updates),
      DesktopNavigationItem(id: "history", label: tr("浏览历史"), symbol: "clock.arrow.circlepath")
    ]
  }

  private var manage: [DesktopNavigationItem] {
    [
      DesktopNavigationItem(id: "me", label: tr("我的"), symbol: "person.crop.circle"),
      DesktopNavigationItem(id: "manageSites", label: tr("站点管理"), symbol: "slider.horizontal.3"),
      DesktopNavigationItem(id: "settings", label: tr("应用设置"), symbol: "gearshape")
    ]
  }

  var body: some View {
    VStack(alignment: .leading, spacing: 0) {
      HStack(spacing: 10) {
        ZStack {
          RoundedRectangle(cornerRadius: 10, style: .continuous)
            .fill(Color.accentColor)
          Image(systemName: "books.vertical.fill")
            .font(.system(size: 15, weight: .semibold))
            .foregroundStyle(.white)
        }
        .frame(width: 34, height: 34)
        VStack(alignment: .leading, spacing: 1) {
          Text("HentaiPark")
            .font(.system(size: 16, weight: .semibold, design: .serif))
          Text(tr("成人内容聚合"))
            .font(.system(size: 11))
            .foregroundStyle(.secondary)
        }
      }
      .padding(.horizontal, 16)
      .padding(.top, 18)
      .padding(.bottom, 16)

      ScrollView {
        VStack(alignment: .leading, spacing: 18) {
          group(tr("浏览"), browse)
          group(tr("我的内容"), library)
          group(tr("管理"), manage)
        }
        .padding(.horizontal, 10)
        .padding(.bottom, 18)
      }

      Divider()

      VStack(spacing: 8) {
        Button {
          onIncognito(!incognito)
        } label: {
          HStack(spacing: 9) {
            Image(systemName: incognito ? "eye.slash.fill" : "eye.slash")
              .foregroundStyle(incognito ? Color.accentColor : .secondary)
            Text(tr("无痕模式"))
            Spacer()
            Text(tr(incognito ? "已开启" : "已关闭"))
              .font(.caption)
              .foregroundStyle(incognito ? Color.accentColor : .secondary)
          }
          .padding(.horizontal, 10)
          .frame(height: 36)
          .contentShape(Rectangle())
        }
        .buttonStyle(.plain)
        .disabled(busy)

        HStack {
          Circle()
            .fill(incognito ? Color.accentColor : Color.secondary.opacity(0.45))
            .frame(width: 7, height: 7)
          Text(tr(incognito ? "无痕浏览不会写入历史" : "退出时保留阅读进度"))
            .font(.caption)
            .foregroundStyle(.secondary)
          Spacer()
        }
        .padding(.horizontal, 12)
      }
      .padding(.vertical, 12)
    }
    .frame(width: 224)
    .background(.regularMaterial)
  }

  private func group(_ title: String, _ items: [DesktopNavigationItem]) -> some View {
    VStack(alignment: .leading, spacing: 4) {
      Text(title)
        .font(.system(size: 11, weight: .semibold))
        .foregroundStyle(.secondary)
        .padding(.horizontal, 10)
        .padding(.bottom, 2)
      ForEach(items) { item in
        Button {
          onSelect(item.id)
        } label: {
          HStack(spacing: 10) {
            Image(systemName: item.symbol)
              .font(.system(size: 14, weight: .medium))
              .frame(width: 18)
            Text(tr(item.label))
              .font(.system(size: 13, weight: selected == item.id ? .semibold : .regular))
            Spacer(minLength: 4)
            if let badge = item.badge, badge > 0 {
              Text(badge > 99 ? "99+" : String(badge))
                .font(.system(size: 10, weight: .semibold).monospacedDigit())
                .foregroundStyle(Color.accentColor)
                .padding(.horizontal, 6)
                .padding(.vertical, 2)
                .background(Color.accentColor.opacity(0.12), in: Capsule())
            }
          }
          .foregroundStyle(selected == item.id ? Color.primary : Color.secondary)
          .padding(.horizontal, 10)
          .frame(height: 38)
          .background(
            RoundedRectangle(cornerRadius: 9, style: .continuous)
              .fill(selected == item.id ? Color.accentColor.opacity(0.13) : Color.clear)
          )
          .overlay(
            RoundedRectangle(cornerRadius: 9, style: .continuous)
              .stroke(selected == item.id ? Color.accentColor.opacity(0.22) : Color.clear, lineWidth: 1)
          )
          .contentShape(Rectangle())
        }
        .buttonStyle(.plain)
        .accessibilityAddTraits(selected == item.id ? .isSelected : [])
      }
    }
  }
}

struct DesktopPageHeader<Actions: View>: View {
  let title: String
  let subtitle: String?
  let symbol: String
  let actions: Actions

  init(_ title: String, subtitle: String? = nil, symbol: String,
       @ViewBuilder actions: () -> Actions) {
    self.title = title
    self.subtitle = subtitle
    self.symbol = symbol
    self.actions = actions()
  }

  var body: some View {
    HStack(alignment: .top, spacing: 16) {
      ZStack {
        RoundedRectangle(cornerRadius: 12, style: .continuous)
          .fill(Color.accentColor.opacity(0.12))
        Image(systemName: symbol)
          .font(.system(size: 19, weight: .semibold))
          .foregroundStyle(Color.accentColor)
      }
      .frame(width: 44, height: 44)

      VStack(alignment: .leading, spacing: 4) {
        Text(title)
          .font(.system(size: 28, weight: .semibold, design: .serif))
          .lineLimit(1)
        if let subtitle {
          Text(subtitle)
            .font(.system(size: 12))
            .foregroundStyle(.secondary)
            .fixedSize(horizontal: false, vertical: true)
        }
      }
      Spacer(minLength: 12)
      actions
        .controlSize(.regular)
    }
  }
}

extension DesktopPageHeader where Actions == EmptyView {
  init(_ title: String, subtitle: String? = nil, symbol: String) {
    self.init(title, subtitle: subtitle, symbol: symbol) { EmptyView() }
  }
}

struct DesktopHomePage: View {
  let session: ProgressSession
  let library: SourceLibrary
  let locale: String
  let incognito: Bool
  let tr: (String) -> String
  let interests: [String]
  let works: [LibraryWork]
  let stats: [String: FavoriteCardInfo]
  let revision: Int
  @Binding var query: String
  let search: (String) -> Void
  let history: (String?) -> Void
  let reverseImage: () -> Void
  let rankings: () -> Void
  let allSites: () -> Void
  let subscriptions: () -> Void
  let openWork: (LibraryWork, String) -> Void
  let openDomain: (String) -> Void
  let openSite: (InstalledSite) -> Void
  let openRemoteWork: (InstalledSite, SiteWork) -> Void
  let references: (String, [InstalledSite]) -> Void
  let capabilities: ([InstalledSite]) -> Void

  @State private var sites: [InstalledSite] = []
  @State private var order: [String] = []
  @State private var dataSaver = false
  @State private var loading = true
  @State private var failed = false
  @State private var attempt = 0
  @State private var dimension = "all"
  @State private var media = "all"
  @State private var scopeSaving = false
  @State private var scopeFailed = false
  @StateObject private var translation = TranslationPage()

  private var visibleCategories: [AppleCategoryOption] {
    let allowed = Set(interests)
    return discoveryDomains(order: order, dimension: dimension, media: media)
      .compactMap { id in appleCategoryOptions.first { $0.id == id } }
      .filter { option in
        guard allowed.isEmpty || allowed.contains(option.id) else { return false }
        return !sitesFor(option.id).isEmpty || sites.contains { $0.offersReference(in: option.id) }
      }
  }

  private var featuredSites: [InstalledSite] {
    sites.filter { $0.isBrowsableSite && $0.entryFeed != nil && $0.unavailable != true }
      .prefix(3)
      .map { $0 }
  }

  var body: some View {
    ScrollView {
      VStack(alignment: .leading, spacing: 24) {
        DesktopPageHeader(tr("发现"), subtitle: tr("从内容分类、站点或跨站搜索开始浏览"), symbol: "sparkles") {
          HStack(spacing: 8) {
            Button(tr("图片反搜"), action: reverseImage)
              .buttonStyle(.desktopSecondary)
              .accessibilityIdentifier("reverse-image")
            Button(tr("排行榜"), action: rankings)
              .buttonStyle(.desktopSecondary)
            Button(tr("全部站点"), action: allSites)
              .buttonStyle(.desktopSecondary)
          }
        }

        searchCard
        scopeBar

        if hasNoContent {
          emptyState
        } else {
          continueSection
          categorySection
          if !featuredSites.isEmpty, !dataSaver {
            recommendations
          }
        }
      }
      .frame(maxWidth: 1380, alignment: .leading)
      .padding(.horizontal, 28)
      .padding(.top, 24)
      .padding(.bottom, 40)
      .frame(maxWidth: .infinity, alignment: .top)
    }
    .task(id: "\(revision)/\(attempt)") {
      loading = true
      failed = false
      do {
        let settings = try await session.privacySettings()
        let values = try await session.installedSites(library)
        try Task.checkCancellation()
        order = settings.domainOrder ?? []
        dimension = settings.homeDimension ?? "all"
        media = settings.homeMedia ?? "all"
        dataSaver = (settings.dataSavingMode ?? "off") != "off"
        sites = values
        capabilities(values)
      } catch {
        if !Task.isCancelled { failed = true }
      }
      if !Task.isCancelled { loading = false }
    }
  }

  private var hasNoContent: Bool { sites.isEmpty && works.isEmpty }

  private var searchCard: some View {
    DesktopSearchField(placeholder: tr("搜索作品、标签、链接或番号"), text: $query,
                       submitTitle: tr("搜索")) {
      submitSearch()
    }
    .accessibilityIdentifier("desktop-home-search")
    .shadow(color: .black.opacity(0.035), radius: 12, y: 4)
  }

  private var emptyState: some View {
    VStack(spacing: 12) {
      Image(systemName: failed ? "exclamationmark.triangle" : "square.grid.2x2")
        .font(.system(size: 32, weight: .light))
        .foregroundStyle(.secondary)
      Text(tr(failed ? "站点加载失败，请重试" : "正在准备内容"))
        .font(.headline)
      Text(tr("安装站点后，这里会显示内容分类、继续阅读和站点推荐。"))
        .font(.caption)
        .foregroundStyle(.secondary)
      if failed {
        Button(tr("重试")) { attempt += 1 }
      }
    }
    .frame(maxWidth: .infinity)
    .padding(.vertical, 56)
    .background(
      RoundedRectangle(cornerRadius: 16, style: .continuous)
        .fill(Color(nsColor: .controlBackgroundColor))
    )
  }

  private var scopeBar: some View {
    HStack(spacing: 14) {
      DesktopMenuPicker(
        title: tr("内容范围"),
        value: dimension,
        options: [
          DesktopMenuOption(id: "all", label: tr("全部")),
          DesktopMenuOption(id: "twoD", label: tr("二次元")),
          DesktopMenuOption(id: "threeD", label: tr("三次元"))
        ],
        choose: { saveScope(dimension: $0, media: media) }
      )
      .disabled(scopeSaving)

      DesktopMenuPicker(
        title: tr("媒体类型"),
        value: media,
        options: [
          DesktopMenuOption(id: "all", label: tr("全部")),
          DesktopMenuOption(id: "image", label: tr("图片")),
          DesktopMenuOption(id: "video", label: tr("视频")),
          DesktopMenuOption(id: "voice", label: tr("音频")),
          DesktopMenuOption(id: "other", label: tr("其他"))
        ],
        choose: { saveScope(dimension: dimension, media: $0) }
      )
      .disabled(scopeSaving)

      if scopeFailed {
        Text(tr("保存失败，请重试"))
          .font(.caption)
          .foregroundStyle(.red)
      }
      Spacer()
      TranslationControls(page: translation, tr: tr)
    }
    .font(.system(size: 12))
  }

  private func saveScope(dimension next: String, media nextMedia: String) {
    guard !scopeSaving else { return }
    scopeSaving = true
    scopeFailed = false
    Task {
      defer { scopeSaving = false }
      do {
        try await session.setDiscoveryScope(dimension: next, media: nextMedia)
        dimension = next
        media = nextMedia
      } catch {
        scopeFailed = true
      }
    }
  }

  private var continueSection: some View {
    VStack(alignment: .leading, spacing: 12) {
      sectionHeader(tr("继续阅读"), detail: works.isEmpty ? nil : tr("最近阅读的作品"), action: {
        history(nil)
      })
      if works.isEmpty {
        HStack(spacing: 12) {
          Image(systemName: "book.closed")
            .foregroundStyle(.secondary)
          Text(tr("没有继续阅读的作品"))
            .font(.system(size: 13))
            .foregroundStyle(.secondary)
          Spacer()
          Button(tr("浏览全部站点"), action: allSites)
        }
        .padding(16)
        .background(
          RoundedRectangle(cornerRadius: 14, style: .continuous)
            .fill(Color(nsColor: .controlBackgroundColor))
        )
      } else {
        ScrollView(.horizontal, showsIndicators: false) {
          HStack(alignment: .top, spacing: 12) {
            ForEach(works.prefix(12), id: \.libraryID) { work in
              desktopContinueCard(work)
            }
          }
          .padding(.vertical, 2)
        }
      }
    }
  }

  private var categorySection: some View {
    VStack(alignment: .leading, spacing: 12) {
      sectionHeader(tr("内容分类"), detail: tr("{value0} 个分类").replacingOccurrences(of: "{value0}", with: String(visibleCategories.count)))
      LazyVGrid(columns: [GridItem(.adaptive(minimum: 210, maximum: 310), spacing: 12, alignment: .top)],
                alignment: .leading, spacing: 12) {
        ForEach(visibleCategories) { option in
          let rows = sitesFor(option.id)
          let catalogs = sites.filter { $0.offersReference(in: option.id) }
          Button {
            openDomain(option.id)
          } label: {
            HStack(alignment: .top, spacing: 12) {
              ZStack {
                RoundedRectangle(cornerRadius: 10, style: .continuous)
                  .fill(Color.accentColor.opacity(0.1))
                Image(systemName: categorySymbol(option.id))
                  .font(.system(size: 17, weight: .medium))
                  .foregroundStyle(Color.accentColor)
              }
              .frame(width: 40, height: 40)
              VStack(alignment: .leading, spacing: 5) {
                Text(tr(option.label))
                  .font(.system(size: 15, weight: .semibold, design: .serif))
                  .foregroundStyle(.primary)
                Text(siteCountLabel(rows.count, catalogs: catalogs.count))
                  .font(.system(size: 11))
                  .foregroundStyle(.secondary)
                Text(rows.prefix(3).compactMap { $0.name ?? $0.key }.joined(separator: " · "))
                  .font(.system(size: 11))
                  .foregroundStyle(.tertiary)
                  .lineLimit(1)
              }
              Spacer(minLength: 0)
              Image(systemName: "chevron.right")
                .font(.system(size: 10, weight: .semibold))
                .foregroundStyle(.tertiary)
                .padding(.top, 13)
            }
            .padding(14)
            .frame(maxWidth: .infinity, minHeight: 88, alignment: .leading)
            .background(
              RoundedRectangle(cornerRadius: 14, style: .continuous)
                .fill(Color(nsColor: .controlBackgroundColor))
            )
            .overlay(
              RoundedRectangle(cornerRadius: 14, style: .continuous)
                .stroke(Color.primary.opacity(0.075), lineWidth: 1)
            )
            .contentShape(Rectangle())
          }
          .buttonStyle(.plain)
        }
      }
    }
  }

  private var recommendations: some View {
    VStack(alignment: .leading, spacing: 18) {
      sectionHeader(tr("站点推荐"), detail: tr("来自已启用的内容站点"))
      ForEach(featuredSites) { site in
        DesktopSiteShelf(session: session, library: library, site: site, locale: locale, incognito: incognito,
                         tr: tr, translation: translation, revision: revision,
                         open: { openRemoteWork(site, $0) }, openSite: { openSite(site) })
      }
    }
  }

  private func submitSearch() {
    let term = query.trimmingCharacters(in: .whitespacesAndNewlines)
    if !term.isEmpty { search(term) }
  }

  private func sitesFor(_ category: String) -> [InstalledSite] {
    sites.filter { $0.isBrowsableSite && $0.category == category }
  }

  private func siteCountLabel(_ rows: Int, catalogs: Int) -> String {
    var parts = [tr("{value0} 个站点").replacingOccurrences(of: "{value0}", with: String(rows))]
    if catalogs > 0 {
      parts.append(tr("{value0} 个资料站").replacingOccurrences(of: "{value0}", with: String(catalogs)))
    }
    return parts.joined(separator: " · ")
  }

  private func sectionHeader(_ title: String, detail: String?, action: (() -> Void)? = nil) -> some View {
    DesktopSectionHeader(title: title, detail: detail, action: action, tr: tr)
  }

  private func desktopContinueCard(_ work: LibraryWork) -> some View {
    let info = stats[work.source + ":" + work.workId]
    return Button {
      if let chapter = work.historyChapter {
        openWork(work, chapter)
      }
    } label: {
      VStack(alignment: .leading, spacing: 0) {
        ZStack {
          RoundedRectangle(cornerRadius: 11, style: .continuous)
            .fill(Color.accentColor.opacity(0.08))
          if let cover = info?.cover, !cover.isEmpty {
            DesktopRemoteImage(session: session, source: work.source, address: cover, maxSize: 420) { image in
              Image(decorative: image, scale: 1)
                .resizable()
                .scaledToFill()
            } placeholder: {
              Image(systemName: mediaSymbol(work.media))
                .font(.system(size: 28, weight: .light))
                .foregroundStyle(Color.accentColor.opacity(0.8))
            }
          } else {
            Image(systemName: mediaSymbol(work.media))
              .font(.system(size: 28, weight: .light))
              .foregroundStyle(Color.accentColor.opacity(0.8))
          }
        }
        .frame(width: 168, height: 108)
        .clipShape(RoundedRectangle(cornerRadius: 11, style: .continuous))
        Text(work.title)
          .font(.system(size: 13, weight: .medium))
          .lineLimit(2)
          .multilineTextAlignment(.leading)
          .frame(width: 168, alignment: .leading)
          .padding(.top, 8)
        Text(work.source)
          .font(.system(size: 10))
          .foregroundStyle(.secondary)
          .lineLimit(1)
          .frame(width: 168, alignment: .leading)
          .padding(.top, 2)
      }
      .contentShape(Rectangle())
    }
    .buttonStyle(.plain)
    .help(work.title)
  }

  private func categorySymbol(_ id: String) -> String {
    switch id {
    case "feed": return "newspaper"
    case "doujin": return "books.vertical"
    case "anime": return "play.rectangle"
    case "aiDrama": return "sparkles.tv"
    case "jav", "adult": return "film"
    case "shortvideo", "recording": return "rectangle.portrait.on.rectangle.portrait"
    case "gallery", "illustration": return "photo.on.rectangle.angled"
    case "game", "onlineGame": return "gamecontroller"
    case "live": return "dot.radiowaves.left.and.right"
    case "novel": return "text.book.closed"
    case "tavern": return "bubble.left.and.bubble.right"
    case "asmr": return "headphones"
    default: return "square.grid.2x2"
    }
  }
}

struct DesktopCollectionPage: View {
  let works: [LibraryWork]
  let allWorks: [LibraryWork]
  let options: ShelfOptions
  let session: ProgressSession
  let tr: (String) -> String
  let playlists: () -> Void
  let updates: () -> Void
  let subscriptions: () -> Void
  let manageCategories: () -> Void
  let details: (LibraryWork) -> Void
  let open: (LibraryWork, String) -> Void

  private var unread: Int64 {
    works.reduce(0) { total, work in
      total + (options.stats[work.source + ":" + work.workId]?.unread ?? 0)
    }
  }

  private var downloaded: Int {
    works.filter { options.stats[$0.source + ":" + $0.workId]?.downloaded == true }.count
  }

  var body: some View {
    ScrollView {
      VStack(alignment: .leading, spacing: 20) {
        DesktopPageHeader(tr("收藏"), subtitle: tr("整理关注的作品、分类与更新"), symbol: "heart") {
          HStack(spacing: 8) {
            Button(tr("播放列表"), action: playlists)
              .buttonStyle(.desktopSecondary)
              .accessibilityIdentifier("saved-author-playlists")
            Button(tr("书库更新"), action: updates)
              .buttonStyle(.desktopSecondary)
            Button(tr("订阅更新"), action: subscriptions)
              .buttonStyle(.desktopSecondary)
          }
        }

        HStack(spacing: 10) {
          metric(tr("作品"), String(works.count), "books.vertical")
          metric(tr("未读"), String(unread), "circle.fill")
          metric(tr("已下载"), String(downloaded), "arrow.down.circle")
        }

        HStack(alignment: .top, spacing: 20) {
          VStack(alignment: .leading, spacing: 14) {
            if works.isEmpty {
              VStack(spacing: 10) {
                Image(systemName: "heart")
                  .font(.system(size: 30, weight: .light))
                  .foregroundStyle(.secondary)
                Text(tr("还没有收藏"))
                  .font(.headline)
                Text(tr("在作品详情中收藏后，会显示在这里。"))
                  .font(.caption)
                  .foregroundStyle(.secondary)
              }
              .frame(maxWidth: .infinity)
              .padding(.vertical, 52)
              .background(
                RoundedRectangle(cornerRadius: 16, style: .continuous)
                  .fill(Color(nsColor: .controlBackgroundColor))
              )
            } else {
              ShelfWorkGrid(options: options, works: works, session: session, tr: tr,
                            details: details, open: open)
            }
          }
          .frame(maxWidth: .infinity, alignment: .leading)

          if !works.isEmpty {
            VStack(alignment: .leading, spacing: 12) {
              Text(tr("筛选与整理"))
                .font(.system(size: 13, weight: .semibold))
              ShelfControls(options: options, session: session, visible: works,
                            sources: Array(Set(allWorks.filter(\.favorite).map(\.source))).sorted(),
                            incognito: false, tr: tr, manageCategories: manageCategories)
              Text(tr("共 {value0} 部作品").replacingOccurrences(of: "{value0}", with: String(works.count)))
                .font(.caption)
                .foregroundStyle(.secondary)
            }
            .padding(14)
            .frame(width: 230, alignment: .leading)
            .background(
              RoundedRectangle(cornerRadius: 14, style: .continuous)
                .fill(Color(nsColor: .controlBackgroundColor))
            )
            .overlay(
              RoundedRectangle(cornerRadius: 14, style: .continuous)
                .stroke(Color.primary.opacity(0.075), lineWidth: 1)
            )
          }
        }
      }
      .frame(maxWidth: 1380, alignment: .leading)
      .padding(.horizontal, 28)
      .padding(.top, 24)
      .padding(.bottom, 40)
      .frame(maxWidth: .infinity, alignment: .top)
    }
  }

  private func metric(_ label: String, _ value: String, _ symbol: String) -> some View {
    HStack(spacing: 10) {
      Image(systemName: symbol)
        .font(.system(size: 13, weight: .semibold))
        .foregroundStyle(Color.accentColor)
        .frame(width: 26, height: 26)
        .background(Color.accentColor.opacity(0.1), in: RoundedRectangle(cornerRadius: 7, style: .continuous))
      VStack(alignment: .leading, spacing: 1) {
        Text(value).font(.system(size: 15, weight: .semibold).monospacedDigit())
        Text(label).font(.system(size: 10)).foregroundStyle(.secondary)
      }
      Spacer(minLength: 0)
    }
    .padding(.horizontal, 12)
    .frame(maxWidth: 180, minHeight: 52)
    .background(
      RoundedRectangle(cornerRadius: 12, style: .continuous)
        .fill(Color(nsColor: .controlBackgroundColor))
    )
    .overlay(
      RoundedRectangle(cornerRadius: 12, style: .continuous)
        .stroke(Color.primary.opacity(0.07), lineWidth: 1)
    )
  }
}

struct DesktopMePage: View {
  let tr: (String) -> String
  let incognito: Bool
  let busy: Bool
  let historyCount: Int
  let favoriteCount: Int
  let onIncognito: (Bool) -> Void
  let onSettings: () -> Void
  let onSites: () -> Void
  let onManageSites: () -> Void
  let onTavern: () -> Void
  let onCategories: () -> Void
  let onHistory: () -> Void
  let onSubscriptions: () -> Void
  let onRecordings: () -> Void

  var body: some View {
    ScrollView {
      VStack(alignment: .leading, spacing: 22) {
        DesktopPageHeader(tr("我的"), subtitle: tr("管理账号状态、站点、内容库与应用偏好"), symbol: "person.crop.circle")

        HStack(spacing: 10) {
          summary(tr("收藏"), favoriteCount, "heart")
          summary(tr("历史"), historyCount, "clock")
          summary(tr("无痕模式"), incognito ? 1 : 0, incognito ? "eye.slash.fill" : "eye.slash")
        }

        VStack(alignment: .leading, spacing: 12) {
          Text(tr("内容"))
            .font(.system(size: 18, weight: .semibold, design: .serif))
          LazyVGrid(columns: [GridItem(.adaptive(minimum: 250, maximum: 420), spacing: 12)],
                    alignment: .leading, spacing: 12) {
            row(tr("全部站点"), detail: tr("浏览已安装的内容站点"), symbol: "square.grid.2x2", action: onSites)
            row(tr("站点管理"), detail: tr("调整顺序、启用状态与分类"), symbol: "slider.horizontal.3", action: onManageSites)
            row(tr("角色卡与世界书"), detail: tr("打开本地酒馆资源库"), symbol: "bubble.left.and.bubble.right", action: onTavern)
            row(tr("管理分类"), detail: tr("整理收藏与下载的分类"), symbol: "folder", action: onCategories)
            row(tr("浏览历史"), detail: tr("查看最近打开的作品"), symbol: "clock.arrow.circlepath", action: onHistory)
            row(tr("订阅更新"), detail: tr("管理订阅目标和更新记录"), symbol: "bell", action: onSubscriptions)
            row(tr("录制分卷"), detail: tr("查看直播录制保存的内容"), symbol: "record.circle", action: onRecordings)
          }
        }

        VStack(alignment: .leading, spacing: 12) {
          Text(tr("隐私与应用"))
            .font(.system(size: 18, weight: .semibold, design: .serif))
          HStack(spacing: 12) {
            Toggle(isOn: Binding(get: { incognito }, set: onIncognito)) {
              VStack(alignment: .leading, spacing: 2) {
                Text(tr("无痕模式"))
                  .font(.system(size: 13, weight: .medium))
                Text(tr("本次浏览不写入历史"))
                  .font(.system(size: 11))
                  .foregroundStyle(.secondary)
              }
            }
            .toggleStyle(.switch)
            .disabled(busy)
            Spacer()
            Button(tr("应用设置"), action: onSettings)
              .buttonStyle(.desktopPrimary)
          }
          .padding(16)
          .background(
            RoundedRectangle(cornerRadius: 14, style: .continuous)
              .fill(Color(nsColor: .controlBackgroundColor))
          )
          .overlay(
            RoundedRectangle(cornerRadius: 14, style: .continuous)
              .stroke(Color.primary.opacity(0.07), lineWidth: 1)
          )
        }
      }
      .frame(maxWidth: 1380, alignment: .leading)
      .padding(.horizontal, 28)
      .padding(.top, 24)
      .padding(.bottom, 40)
      .frame(maxWidth: .infinity, alignment: .top)
    }
  }

  private func summary(_ label: String, _ value: Int, _ symbol: String) -> some View {
    HStack(spacing: 12) {
      Image(systemName: symbol)
        .font(.system(size: 17, weight: .medium))
        .foregroundStyle(Color.accentColor)
        .frame(width: 36, height: 36)
        .background(Color.accentColor.opacity(0.1), in: RoundedRectangle(cornerRadius: 9, style: .continuous))
      VStack(alignment: .leading, spacing: 2) {
        Text(String(value)).font(.system(size: 20, weight: .semibold).monospacedDigit())
        Text(label).font(.system(size: 11)).foregroundStyle(.secondary)
      }
      Spacer()
    }
    .padding(14)
    .frame(maxWidth: 230)
    .background(
      RoundedRectangle(cornerRadius: 14, style: .continuous)
        .fill(Color(nsColor: .controlBackgroundColor))
    )
    .overlay(
      RoundedRectangle(cornerRadius: 14, style: .continuous)
        .stroke(Color.primary.opacity(0.07), lineWidth: 1)
    )
  }

  private func row(_ title: String, detail: String, symbol: String, action: @escaping () -> Void) -> some View {
    Button(action: action) {
      HStack(spacing: 12) {
        Image(systemName: symbol)
          .font(.system(size: 15, weight: .medium))
          .foregroundStyle(Color.accentColor)
          .frame(width: 34, height: 34)
          .background(Color.accentColor.opacity(0.09), in: RoundedRectangle(cornerRadius: 9, style: .continuous))
        VStack(alignment: .leading, spacing: 3) {
          Text(tr(title)).font(.system(size: 13, weight: .medium)).foregroundStyle(.primary)
          Text(tr(detail)).font(.system(size: 11)).foregroundStyle(.secondary).lineLimit(1)
        }
        Spacer()
        Image(systemName: "chevron.right")
          .font(.system(size: 10, weight: .semibold))
          .foregroundStyle(.tertiary)
      }
      .padding(13)
      .frame(maxWidth: .infinity, minHeight: 62, alignment: .leading)
      .background(
        RoundedRectangle(cornerRadius: 13, style: .continuous)
          .fill(Color(nsColor: .controlBackgroundColor))
      )
      .overlay(
        RoundedRectangle(cornerRadius: 13, style: .continuous)
          .stroke(Color.primary.opacity(0.07), lineWidth: 1)
      )
      .contentShape(Rectangle())
    }
    .buttonStyle(.plain)
  }
}

struct DesktopDomainPage: View {
  let option: AppleCategoryOption
  let session: ProgressSession
  let library: SourceLibrary
  let tr: (String) -> String
  let search: () -> Void
  let history: () -> Void
  let references: ([InstalledSite]) -> Void
  let openSite: (InstalledSite) -> Void
  @State private var sites: [InstalledSite] = []
  @State private var failed = false

  private var rows: [InstalledSite] {
    sites.filter { $0.isBrowsableSite && $0.category == option.id }
  }
  private var catalogs: [InstalledSite] {
    sites.filter { $0.offersReference(in: option.id) }
  }

  var body: some View {
    ScrollView {
      VStack(alignment: .leading, spacing: 20) {
        DesktopPageHeader(tr(option.label), subtitle: tr("浏览站点，或在当前分类中跨站搜索"), symbol: "square.grid.2x2") {
          HStack(spacing: 8) {
            Button(tr("搜索"), action: search)
              .buttonStyle(.desktopPrimary)
            if !catalogs.isEmpty {
              Button(tr("搜索作品资料")) { references(catalogs) }
                .buttonStyle(.desktopSecondary)
            }
            Button(tr("历史"), action: history)
              .buttonStyle(.desktopSecondary)
          }
        }

        if failed {
          VStack(spacing: 8) {
            Text(tr("站点加载失败，请重试")).foregroundStyle(.secondary)
            Button(tr("重试")) { retry += 1 }
          }
          .padding(.vertical, 40)
        } else if sites.isEmpty {
          ProgressView()
            .padding(.vertical, 40)
        } else if rows.isEmpty && catalogs.isEmpty {
          Text(tr("暂无内容"))
            .foregroundStyle(.secondary)
            .padding(.vertical, 40)
        } else {
          if !rows.isEmpty {
            VStack(alignment: .leading, spacing: 12) {
              Text(tr("内容站点"))
                .font(.system(size: 18, weight: .semibold, design: .serif))
              LazyVGrid(columns: [GridItem(.adaptive(minimum: 240, maximum: 380), spacing: 12)],
                        alignment: .leading, spacing: 12) {
                ForEach(rows) { site in
                  siteCard(site, detail: site.entryFeed == nil ? tr("可使用站内搜索") : tr("打开站点推荐"))
                }
              }
            }
          }
          if !catalogs.isEmpty {
            VStack(alignment: .leading, spacing: 12) {
              Text(tr("作品资料"))
                .font(.system(size: 18, weight: .semibold, design: .serif))
              LazyVGrid(columns: [GridItem(.adaptive(minimum: 240, maximum: 380), spacing: 12)],
                        alignment: .leading, spacing: 12) {
                ForEach(catalogs) { site in
                  Button { openSite(site) } label: {
                    cardLabel(site.name ?? site.key, detail: tr("浏览榜单、资料与搜索"), symbol: "list.bullet.rectangle")
                  }
                  .buttonStyle(.plain)
                }
              }
            }
          }
        }
      }
      .frame(maxWidth: 1380, alignment: .leading)
      .padding(.horizontal, 28)
      .padding(.top, 24)
      .padding(.bottom, 40)
      .frame(maxWidth: .infinity, alignment: .top)
    }
    .task(id: retry) {
      failed = false
      do {
        let values = try await session.installedSites(library)
        try Task.checkCancellation()
        sites = values
      } catch {
        if !Task.isCancelled { failed = true }
      }
    }
  }

  @State private var retry = 0

  private func siteCard(_ site: InstalledSite, detail: String) -> some View {
    Button { openSite(site) } label: {
      cardLabel(site.name ?? site.key, detail: detail, symbol: "globe.asia.australia")
    }
    .buttonStyle(.plain)
    .contextMenu {
      Button(tr("打开站点")) { openSite(site) }
    }
  }

  private func cardLabel(_ title: String, detail: String, symbol: String) -> some View {
    HStack(spacing: 12) {
      Image(systemName: symbol)
        .font(.system(size: 16, weight: .medium))
        .foregroundStyle(Color.accentColor)
        .frame(width: 38, height: 38)
        .background(Color.accentColor.opacity(0.09), in: RoundedRectangle(cornerRadius: 10, style: .continuous))
      VStack(alignment: .leading, spacing: 3) {
        Text(title).font(.system(size: 13, weight: .semibold)).foregroundStyle(.primary)
        Text(detail).font(.system(size: 11)).foregroundStyle(.secondary)
      }
      Spacer()
      Image(systemName: "chevron.right")
        .font(.system(size: 10, weight: .semibold))
        .foregroundStyle(.tertiary)
    }
    .padding(14)
    .frame(maxWidth: .infinity, minHeight: 68, alignment: .leading)
    .background(
      RoundedRectangle(cornerRadius: 13, style: .continuous)
        .fill(Color(nsColor: .controlBackgroundColor))
    )
    .overlay(
      RoundedRectangle(cornerRadius: 13, style: .continuous)
        .stroke(Color.primary.opacity(0.07), lineWidth: 1)
    )
    .contentShape(Rectangle())
  }
}

struct DesktopSiteShelf: View {
  let session: ProgressSession
  let library: SourceLibrary
  let site: InstalledSite
  let locale: String
  let incognito: Bool
  let tr: (String) -> String
  @ObservedObject var translation: TranslationPage
  let revision: Int
  let open: (SiteWork) -> Void
  let openSite: () -> Void
  @StateObject private var prompt = SitePrompt()
  @State private var works: [SiteWork] = []
  @State private var loading = true
  @State private var failed = false
  @State private var attempt = 0

  var body: some View {
    VStack(alignment: .leading, spacing: 10) {
      HStack {
        Text(site.name ?? site.key)
          .font(.system(size: 15, weight: .semibold, design: .serif))
        Text(tr("站点推荐"))
          .font(.system(size: 10))
          .foregroundStyle(.secondary)
        Spacer()
        Button(tr("打开站点"), action: openSite)
          .buttonStyle(.desktopGhost)
          .font(.system(size: 11))
      }
      if loading {
        ScrollView(.horizontal, showsIndicators: false) {
          HStack(spacing: 12) {
            ForEach(0..<5, id: \.self) { _ in
              RoundedRectangle(cornerRadius: 10, style: .continuous)
                .fill(Color.primary.opacity(0.055))
                .frame(width: 146, height: 112)
            }
          }
        }
        .disabled(true)
      } else if failed {
        HStack {
          Text(tr("站点加载失败，请重试")).font(.caption).foregroundStyle(.secondary)
          Button(tr("重试")) { attempt += 1 }.buttonStyle(.desktopSecondary)
        }
      } else if works.isEmpty {
        Text(tr("暂无内容")).font(.caption).foregroundStyle(.secondary)
      } else {
        ScrollView(.horizontal, showsIndicators: false) {
          HStack(alignment: .top, spacing: 12) {
            ForEach(works) { work in
              DesktopRemoteWorkCard(session: session, library: library, site: site, work: work,
                                    locale: locale, translation: translation)
                .onTapGesture { open(work) }
            }
          }
          .padding(.vertical, 2)
        }
      }
    }
    .task(id: "\(revision)/\(attempt)") {
      loading = true
      failed = false
      do {
        let page = try await prompt.perform { ticket in
          try await session.sitePage(library, site: site, keyword: "", page: 1, cursor: nil, confirmation: ticket)
        }
        try Task.checkCancellation()
        works = Array(page.items.prefix(8))
      } catch {
        if !Task.isCancelled { failed = true }
      }
      if !Task.isCancelled { loading = false }
    }
    .siteConfirmation(prompt, tr: tr)
  }
}

struct DesktopRemoteWorkCard: View {
  let session: ProgressSession
  let library: SourceLibrary
  let site: InstalledSite
  let work: SiteWork
  let locale: String
  @ObservedObject var translation: TranslationPage

  var body: some View {
    VStack(alignment: .leading, spacing: 0) {
      ZStack {
        RoundedRectangle(cornerRadius: 10, style: .continuous)
          .fill(Color.accentColor.opacity(0.07))
        if let address = work.cover, !address.isEmpty {
          DesktopRemoteImage(session: session, source: site.key, address: address, maxSize: 420) { image in
            Image(decorative: image, scale: 1)
              .resizable()
              .scaledToFill()
          } placeholder: {
            Image(systemName: "photo")
              .font(.system(size: 24, weight: .light))
              .foregroundStyle(.secondary)
          }
        } else {
          Image(systemName: "photo")
            .font(.system(size: 24, weight: .light))
            .foregroundStyle(.secondary)
        }
      }
      .frame(width: 146, height: 96)
      .clipShape(RoundedRectangle(cornerRadius: 10, style: .continuous))
      RemoteText(original: work.title, dictionary: nil, session: session, library: library,
                 locale: locale, page: translation)
        .font(.system(size: 12, weight: .medium))
        .foregroundStyle(.primary)
        .lineLimit(2)
        .multilineTextAlignment(.leading)
        .frame(width: 146, alignment: .leading)
        .padding(.top, 7)
    }
    .contentShape(Rectangle())
    .help(work.title)
  }
}

struct DesktopRemoteImage<Content: View, Placeholder: View>: View {
  let session: ProgressSession
  let source: String
  let address: String
  let maxSize: Int
  let content: (CGImage) -> Content
  let placeholder: () -> Placeholder
  @Environment(\.blurCovers) private var blurCovers
  @State private var image: CGImage?

  init(session: ProgressSession, source: String, address: String, maxSize: Int,
       @ViewBuilder content: @escaping (CGImage) -> Content,
       @ViewBuilder placeholder: @escaping () -> Placeholder) {
    self.session = session
    self.source = source
    self.address = address
    self.maxSize = maxSize
    self.content = content
    self.placeholder = placeholder
  }

  var body: some View {
    Group {
      if let image {
        content(image)
          .blur(radius: blurCovers ? 14 : 0)
          .clipped()
      } else {
        placeholder()
      }
    }
    .task(id: address) {
      image = nil
      guard let library = InstalledSources.library else { return }
      do {
        let asset = try await session.siteImage(library, site: source, address: address)
        let pixels = try await decodedPage(asset, maxSize: maxSize)
        try Task.checkCancellation()
        image = pixels
      } catch { }
    }
  }
}

struct DesktopDownloadsPage: View {
  let allWorks: [LibraryWork]
  let filtered: [LibraryWork]
  let damaged: [LibraryWork]
  let session: ProgressSession
  let tr: (String) -> String
  let recordings: () -> Void
  let showExports: () -> Void
  let manageCategories: () -> Void
  let details: (LibraryWork) -> Void
  let open: (LibraryWork, String) -> Void
  @ObservedObject var selection: DownloadSelection
  @EnvironmentObject private var downloads: DownloadQueue
  @State private var expanded = Set<LibraryWorkID>()

  private var active: Int {
    allWorks.filter { work in
      guard let state = work.downloadStatus, state != 3 else { return false }
      return !work.invalidDownload && work.pendingDeletion == nil
    }.count
  }

  private var finished: Int {
    allWorks.filter { $0.downloaded && !$0.invalidDownload }.count
  }

  var body: some View {
    ScrollView {
      VStack(alignment: .leading, spacing: 18) {
        DesktopPageHeader(tr("下载"), subtitle: tr("离线内容、导出与录制集中管理"), symbol: "arrow.down.circle") {
          HStack(spacing: 10) {
            DesktopStatusPill(
              text: tr("进行中 {value0}").replacingOccurrences(of: "{value0}", with: String(active)),
              color: active > 0 ? .accentColor : .secondary
            )
            Text(tr("已完成 {value0}").replacingOccurrences(of: "{value0}", with: String(finished)))
              .font(.system(size: 11))
              .foregroundStyle(.secondary)
            Button(tr("录制分卷"), action: recordings)
              .buttonStyle(.desktopSecondary)
          }
        }

        DownloadControls(
          selection: selection,
          works: filtered,
          allWorks: allWorks,
          untypedSources: Set(allWorks.filter {
            $0.downloaded && !$0.invalidDownload && $0.itemKind == nil
          }.map(\.source)),
          session: session,
          tr: tr,
          showExports: showExports,
          manageCategories: manageCategories
        )

        if downloads.failed {
          HStack(spacing: 10) {
            Image(systemName: "exclamationmark.triangle")
              .foregroundStyle(.orange)
            Text(tr("下载进程异常，请重试")).font(.system(size: 12))
            Spacer()
            Button(tr("重试")) { downloads.refresh() }
              .buttonStyle(.desktopSecondary)
          }
          .padding(14)
          .background(Color.orange.opacity(0.08), in: RoundedRectangle(cornerRadius: 12, style: .continuous))
        }

        if !damaged.isEmpty {
          DesktopSectionHeader(
            title: "待恢复的下载",
            detail: tr("{value0} 条").replacingOccurrences(of: "{value0}", with: String(damaged.count)),
            tr: tr
          )
          VStack(spacing: 8) {
            ForEach(damaged, id: \.libraryID) { work in
              DesktopCard(padding: 14) {
                InvalidDownloadRow(work: work, session: session, tr: tr)
              }
            }
          }
        }

        DesktopSectionHeader(
          title: "下载内容",
          detail: tr("{value0} 项").replacingOccurrences(of: "{value0}", with: String(filtered.count)),
          tr: tr
        )

        if filtered.isEmpty {
          DesktopEmptyState(
            symbol: "arrow.down.circle",
            title: "没有下载任务",
            detail: "在作品详情中选择下载后，离线内容会集中显示在这里。",
            actionTitle: nil,
            action: nil,
            tr: tr
          )
        } else {
          LazyVStack(spacing: 8) {
            ForEach(filtered, id: \.libraryID) { work in
              downloadRow(work)
            }
          }
        }

        DesktopSectionHeader(title: "游戏下载", detail: nil, tr: tr)
        DesktopCard(padding: 14) {
          GameQueueRows(
            session: session,
            media: selection.kind,
            status: selection.status,
            showEmpty: false,
            tr: tr
          )
        }
      }
      .frame(maxWidth: 1380, alignment: .leading)
      .padding(.horizontal, 28)
      .padding(.top, 24)
      .padding(.bottom, 40)
      .frame(maxWidth: .infinity, alignment: .top)
    }
  }

  private func downloadRow(_ work: LibraryWork) -> some View {
    let selected = selection.selected.contains(work.libraryID)
    let expandedRow = expanded.contains(work.libraryID)
    return VStack(alignment: .leading, spacing: 0) {
      Button {
        if selection.selecting {
          if selected { selection.selected.remove(work.libraryID) }
          else { selection.selected.insert(work.libraryID) }
        } else if work.downloaded && !work.chapters.isEmpty {
          if expandedRow { expanded.remove(work.libraryID) } else { expanded.insert(work.libraryID) }
        } else if work.source != "local" {
          details(work)
        }
      } label: {
        HStack(alignment: .center, spacing: 13) {
          ZStack {
            RoundedRectangle(cornerRadius: 10, style: .continuous)
              .fill(Color.accentColor.opacity(0.09))
            if selection.selecting {
              Image(systemName: selected ? "checkmark.circle.fill" : "circle")
                .font(.system(size: 20, weight: .medium))
                .foregroundStyle(selected ? Color.accentColor : Color.secondary)
            } else {
              Image(systemName: mediaSymbol(work.media))
                .font(.system(size: 19, weight: .medium))
                .foregroundStyle(Color.accentColor)
            }
          }
          .frame(width: 44, height: 44)

          VStack(alignment: .leading, spacing: 4) {
            Text(work.title)
              .font(.system(size: 13, weight: .semibold))
              .foregroundStyle(.primary)
              .lineLimit(2)
              .multilineTextAlignment(.leading)
            HStack(spacing: 7) {
              Text(work.source)
              Text("·")
              Text(mediaLabel(work))
              if !work.chapters.isEmpty {
                Text("·")
                Text(tr("{value0} 个章节").replacingOccurrences(of: "{value0}", with: String(work.chapters.count)))
              }
            }
            .font(.system(size: 11))
            .foregroundStyle(.secondary)
            .lineLimit(1)
          }

          Spacer(minLength: 12)

          if let state = work.downloadStatus, state != 3, !work.invalidDownload {
            DesktopStatusPill(text: statusLabel(state), color: statusColor(state))
          } else if work.downloaded && !work.invalidDownload {
            DesktopStatusPill(text: tr("已完成"), color: .green)
          }

          if !selection.selecting && work.downloaded && !work.chapters.isEmpty {
            Image(systemName: expandedRow ? "chevron.up" : "chevron.down")
              .font(.system(size: 10, weight: .bold))
              .foregroundStyle(.tertiary)
          } else if !selection.selecting && work.source != "local" {
            Image(systemName: "chevron.right")
              .font(.system(size: 10, weight: .bold))
              .foregroundStyle(.tertiary)
          }
        }
        .padding(.horizontal, 14)
        .frame(minHeight: 72)
        .contentShape(Rectangle())
      }
      .buttonStyle(.plain)

      if !selection.selecting {
        HStack(spacing: 8) {
          if let state = work.downloadStatus, state != 3,
             !work.invalidDownload, work.pendingDeletion == nil {
            let resume = state == 2 || state == 4
            Button(tr(resume ? (state == 4 ? "重试" : "继续") : "暂停")) {
              Task { await downloads.toggle(work, resume: resume, fallback: session) }
            }
            .buttonStyle(.desktopSecondary)
          }
          if work.downloaded && !work.invalidDownload {
            DownloadRemovalMenu(work: work, session: session, tr: tr)
            DownloadCategoryButton(work: work, session: session, tr: tr)
          }
          if work.source != "local" {
            Button(tr("作品详情")) { details(work) }
              .buttonStyle(.desktopGhost)
          }
          Spacer()
        }
        .padding(.horizontal, 14)
        .padding(.bottom, 12)
      }

      if expandedRow && !selection.selecting {
        Divider().padding(.horizontal, 14)
        VStack(alignment: .leading, spacing: 0) {
          ForEach(work.chapters, id: \.id) { chapter in
            Button {
              open(work, chapter.id)
            } label: {
              HStack(spacing: 9) {
                Image(systemName: "chevron.right")
                  .font(.system(size: 8, weight: .bold))
                  .foregroundStyle(.tertiary)
                Text(chapter.title)
                  .font(.system(size: 12))
                  .foregroundStyle(.primary)
                  .lineLimit(1)
                Spacer()
              }
              .padding(.horizontal, 18)
              .frame(height: 34)
              .contentShape(Rectangle())
            }
            .buttonStyle(.plain)
            if chapter.id != work.chapters.last?.id { Divider().padding(.leading, 36) }
          }
          if work.media == "comic" {
            ComicExportActions(jobs: downloads.exports, work: work, session: session, tr: tr)
              .padding(.horizontal, 14)
              .padding(.bottom, 10)
          }
        }
        .padding(.vertical, 4)
      }
    }
    .background(Color(nsColor: .controlBackgroundColor))
    .clipShape(RoundedRectangle(cornerRadius: 13, style: .continuous))
    .overlay(
      RoundedRectangle(cornerRadius: 13, style: .continuous)
        .stroke(Color.primary.opacity(0.075), lineWidth: 1)
    )
    .modifier(DownloadRowSelectionMenu(
      enabled: work.downloaded && !work.invalidDownload,
      work: work,
      selection: selection,
      tr: tr
    ))
  }

  private func mediaLabel(_ work: LibraryWork) -> String {
    let value = work.itemKind ?? work.media
    switch value {
    case "comic": return tr("漫画")
    case "video": return tr("视频")
    case "voice": return tr("音声")
    case "novel": return tr("小说")
    case "tavern": return tr("酒馆")
    case "game": return tr("游戏")
    case "article": return tr("吃瓜")
    case "bundle": return tr("合集")
    default: return value
    }
  }

  private func statusLabel(_ state: Int32) -> String {
    switch state {
    case 0: return tr("等待下载")
    case 1: return tr("下载中")
    case 2: return tr("已暂停")
    case 3: return tr("已完成")
    case 4: return tr("下载失败")
    default: return tr("未知")
    }
  }

  private func statusColor(_ state: Int32) -> Color {
    switch state {
    case 1: return .accentColor
    case 2: return .orange
    case 3: return .green
    case 4: return .red
    default: return .secondary
    }
  }
}

private func mediaSymbol(_ media: String) -> String {
  switch media {
  case "comic", "novel", "bundle": return "book.closed"
  case "video": return "play.rectangle"
  case "voice": return "headphones"
  case "game": return "gamecontroller"
  case "article": return "doc.text"
  default: return "square.grid.2x2"
  }
}
#endif
