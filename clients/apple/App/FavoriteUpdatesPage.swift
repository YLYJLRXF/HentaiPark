import ParkCore
import SwiftUI

@MainActor struct FavoriteUpdatesPage: View {
  let session: ProgressSession
  let locale: String
  let incognito: Bool
  let tr: (String) -> String
  let back: () -> Void
  @EnvironmentObject private var downloads: DownloadQueue
  @State private var data: FavoriteUpdates?
  @State private var prefs: FavoritePreferences?
  @State private var category: Int64?
  @State private var showFilters = false
  @State private var operation: Task<Void, Never>?
  @State private var result: FavoriteCheck?
  @State private var failed = false
  @State private var entry: FavoriteUpdates.Entry?
  @State private var site: InstalledSite?

  init(session: ProgressSession, locale: String, incognito: Bool, tr: @escaping (String) -> String,
       back: @escaping () -> Void, category: Int64?) {
    self.session = session
    self.locale = locale
    self.incognito = incognito
    self.tr = tr
    self.back = back
    _category = State(initialValue: category)
  }

  var body: some View {
    Group {
      if let entry, let site, let library = InstalledSources.library {
        SiteDetails(session: session, library: library, site: site, workId: entry.id,
                    preview: nil, locale: locale, incognito: incognito, tr: tr) {
          self.entry = nil
        }
      } else {
        #if os(macOS)
        desktopBody
        #else
        VStack(alignment: .leading) {
          HStack {
            Button(tr("返回"), action: back)
            Text(tr("书库更新")).font(.headline)
            Spacer()
            Button(tr("筛选")) { showFilters.toggle() }
          }.padding(.horizontal)
          List {
            if let data {
              Picker(tr("分类"), selection: $category) {
                Text(tr("全部")).tag(nil as Int64?)
                ForEach(data.categories) { group in Text(group.name).tag(Optional(group.id)) }
              }.disabled(operation != nil)
            }
            if showFilters, let prefs {
              Toggle(tr("收藏时选择分类"), isOn: Binding(get: { prefs.askCategoryOnFavorite == true }, set: { enabled in
                run { try await session.askForFavoriteCategory(enabled) }
              }))
              let hours = prefs.libraryUpdateHours ?? 0
              Picker(tr("书库更新"), selection: Binding(get: { hours }, set: { value in
                run { try await session.setFavoriteInterval(value) }
              })) {
                ForEach(Array(Set([0, 6, 12, 24, 48, 168, hours])).sorted(), id: \.self) { item in
                  Text(item == 0 ? tr("关闭") : tr("每 {hours} 小时").replacingOccurrences(of: "{hours}", with: String(item))).tag(item)
                }
              }.disabled(operation != nil)
              ForEach(FavoriteFilter.allCases, id: \.self) { filter in
                Toggle(tr(label(filter)), isOn: Binding(get: { prefs.enabled(filter) }, set: { value in
                  run { try await session.setFavoriteFilter(filter, enabled: value) }
                })).disabled(operation != nil)
              }
            }
            if operation != nil { Button(tr("取消")) { operation?.cancel() } }
            else {
              Button(tr("检查更新")) {
                run {
                  guard let library = InstalledSources.library else { throw SiteReadError.malformed }
                  result = try await session.checkFavorites(library, category: category, force: true)
                  if (result?.chapters ?? 0) > 0 { downloads.didEnqueue() }
                }
              }
            }
            if failed { Button(tr("重试")) { run {} } }
            if let result { Text(status(result)) }
            if let data {
              ForEach(data.items, id: \.self) { row in
                Button {
                  run {
                    guard let library = InstalledSources.library,
                      let installed = try await session.sites(library).first(where: { $0.key == row.source && $0.detail })
                    else { throw SiteReadError.malformed }
                    site = installed
                    entry = row
                  }
                } label: {
                  VStack(alignment: .leading) { Text(row.title); Text(row.label).font(.caption) }
                }.disabled(operation != nil)
              }
            } else if !failed { ProgressView() }
          }
        }
        #endif
      }
    }.task(id: category) {
      result = nil
      failed = false
      do { try await reload() }
      catch { if !Task.isCancelled { failed = true } }
    }.onDisappear { operation?.cancel() }
  }

  #if os(macOS)
  private var desktopBody: some View {
    ScrollView {
      VStack(alignment: .leading, spacing: 18) {
        DesktopPageHeader(tr("书库更新"), subtitle: tr("检查收藏作品的章节更新与自动下载"), symbol: "arrow.triangle.2.circlepath") {
          HStack(spacing: 8) {
            Button(tr("返回"), action: back)
              .buttonStyle(.desktopSecondary)
            Button(tr("筛选")) { showFilters.toggle() }
              .buttonStyle(.desktopSecondary)
            if operation != nil {
              Button(tr("取消")) { operation?.cancel() }
                .buttonStyle(.desktopSecondary)
            } else {
              Button(tr("检查更新")) {
                run {
                  guard let library = InstalledSources.library else { throw SiteReadError.malformed }
                  result = try await session.checkFavorites(library, category: category, force: true)
                  if (result?.chapters ?? 0) > 0 { downloads.didEnqueue() }
                }
              }
              .buttonStyle(.desktopPrimary)
            }
          }
        }

        DesktopCard(padding: 14) {
          HStack(spacing: 12) {
            Text(tr("分类"))
              .font(.system(size: 12))
              .foregroundStyle(.secondary)
            if let data {
              DesktopMenuPicker(
                title: "",
                value: category.flatMap { selected in data.categories.first { $0.id == selected }?.name } ?? tr("全部"),
                options: [DesktopMenuOption(id: "", label: tr("全部"))]
                  + data.categories.map { DesktopMenuOption(id: String($0.id), label: $0.name) },
                choose: { value in category = Int64(value) }
              )
              .disabled(operation != nil)
            } else {
              ProgressView().controlSize(.small)
            }
            Spacer()
            if operation != nil {
              ProgressView().controlSize(.small)
              Text(tr("正在检查书库更新"))
                .font(.system(size: 11))
                .foregroundStyle(.secondary)
            } else if let result {
              DesktopStatusPill(text: status(result), color: (result.failed ?? 0) > 0 ? .orange : .accentColor)
            }
          }
        }

        if showFilters, let prefs {
          DesktopCard {
            VStack(alignment: .leading, spacing: 14) {
              Text(tr("更新筛选"))
                .font(.system(size: 14, weight: .semibold, design: .serif))
              DesktopToggle(isOn: Binding(get: { prefs.askCategoryOnFavorite == true }, set: { enabled in
                run { try await session.askForFavoriteCategory(enabled) }
              }), tr: tr, label: "收藏时选择分类")
              Divider()
              HStack {
                Text(tr("书库更新"))
                  .font(.system(size: 13, weight: .medium))
                Spacer()
                DesktopMenuPicker(
                  title: "",
                  value: intervalLabel(prefs.libraryUpdateHours ?? 0),
                  options: Array(Set([0, 6, 12, 24, 48, 168, prefs.libraryUpdateHours ?? 0])).sorted().map {
                    DesktopMenuOption(id: String($0), label: intervalLabel($0))
                  },
                  choose: { value in
                    guard let hours = Int(value) else { return }
                    run { try await session.setFavoriteInterval(hours) }
                  }
                )
                .disabled(operation != nil)
              }
              Divider()
              ForEach(FavoriteFilter.allCases, id: \.self) { filter in
                DesktopToggle(isOn: Binding(get: { prefs.enabled(filter) }, set: { value in
                  run { try await session.setFavoriteFilter(filter, enabled: value) }
                }), tr: tr, label: label(filter))
                if filter != FavoriteFilter.allCases.last { Divider() }
              }
            }
          }
          .disabled(operation != nil)
        }

        if failed {
          HStack(spacing: 10) {
            Text(tr("操作失败，请重试"))
              .font(.system(size: 12))
              .foregroundStyle(.red)
            Button(tr("重试")) { run {} }
              .buttonStyle(.desktopSecondary)
          }
        }

        if let data {
          if data.items.isEmpty {
            DesktopEmptyState(symbol: "tray", title: "暂无书库更新",
                              detail: "收藏的作品有新章节时会显示在这里。", tr: tr)
          } else {
            DesktopSectionHeader(title: "更新作品", detail: tr("{value0} 部作品").replacingOccurrences(of: "{value0}", with: String(data.items.count)), tr: tr)
            VStack(spacing: 0) {
              ForEach(data.items, id: \.self) { row in
                Button {
                  run {
                    guard let library = InstalledSources.library,
                      let installed = try await session.sites(library).first(where: { $0.key == row.source && $0.detail })
                    else { throw SiteReadError.malformed }
                    site = installed
                    entry = row
                  }
                } label: {
                  HStack(spacing: 12) {
                    ZStack {
                      RoundedRectangle(cornerRadius: 9, style: .continuous)
                        .fill(Color.accentColor.opacity(0.1))
                      Image(systemName: "book.closed")
                        .font(.system(size: 13, weight: .medium))
                        .foregroundStyle(Color.accentColor)
                    }
                    .frame(width: 32, height: 32)
                    VStack(alignment: .leading, spacing: 3) {
                      Text(row.title)
                        .font(.system(size: 13, weight: .medium))
                        .foregroundStyle(.primary)
                        .lineLimit(1)
                      Text(row.label)
                        .font(.system(size: 11))
                        .foregroundStyle(.secondary)
                        .lineLimit(1)
                    }
                    Spacer(minLength: 12)
                    Image(systemName: "chevron.right")
                      .font(.system(size: 9, weight: .semibold))
                      .foregroundStyle(.tertiary)
                  }
                  .padding(.horizontal, 14)
                  .frame(height: 56)
                  .contentShape(Rectangle())
                }
                .buttonStyle(.plain)
                .disabled(operation != nil)
                if row != data.items.last { Divider().padding(.leading, 58) }
              }
            }
            .background(
              RoundedRectangle(cornerRadius: 16, style: .continuous)
                .fill(Color(nsColor: .controlBackgroundColor))
            )
            .overlay(
              RoundedRectangle(cornerRadius: 16, style: .continuous)
                .stroke(Color.primary.opacity(0.07), lineWidth: 1)
            )
          }
        } else if !failed {
          ProgressView().frame(maxWidth: .infinity).padding(.vertical, 60)
        }
      }
      .frame(maxWidth: 980, alignment: .leading)
      .padding(.horizontal, 28)
      .padding(.top, 24)
      .padding(.bottom, 40)
      .frame(maxWidth: .infinity, alignment: .top)
    }
  }

  private func intervalLabel(_ hours: Int) -> String {
    hours == 0 ? tr("关闭") : tr("每 {hours} 小时").replacingOccurrences(of: "{hours}", with: String(hours))
  }
  #endif

  private func label(_ filter: FavoriteFilter) -> String {
    switch filter {
    case .updateOnlyMultiChapter: return "只检查多章节作品"
    case .updateSkipUnread: return "跳过有未读章节的作品"
    case .updateSkipNotStarted: return "跳过还没开始读的作品"
    case .autoDownloadNew: return "自动下载新章节"
    }
  }

  private func status(_ check: FavoriteCheck) -> String {
    if check.busy == true { return tr("正在检查书库更新") }
    let failures = check.failed ?? 0
    let suffix = failures == 0 ? "" : tr("（{value0} 部检查失败）").replacingOccurrences(of: "{value0}", with: String(failures))
    let chapters = check.chapters ?? 0
    if chapters == 0 { return tr("没有新章节{value0}").replacingOccurrences(of: "{value0}", with: suffix) }
    return tr("{value0} 部作品有 {value1} 个新章节").replacingOccurrences(of: "{value0}", with: String(check.updated ?? 0))
      .replacingOccurrences(of: "{value1}", with: String(chapters)) + suffix
  }

  private func reload() async throws {
    let settings = try await session.favoritePreferences()
    let rows = try await session.favoriteUpdates(category: category)
    try Task.checkCancellation()
    prefs = settings
    data = rows
  }

  private func run(_ action: @escaping @MainActor () async throws -> Void) {
    guard operation == nil else { return }
    failed = false
    operation = Task {
      defer { operation = nil }
      do { try await action(); try await reload() }
      catch { if !Task.isCancelled { failed = true } }
    }
  }
}
