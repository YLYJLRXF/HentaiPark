import ParkCore
import SwiftUI
#if os(macOS)
import AppKit
#endif

@MainActor struct AggregateSearchPage: View {
  let session: ProgressSession
  let locale: String
  let incognito: Bool
  let tr: (String) -> String
  let back: () -> Void
  var initialKeyword = ""
  var category: String? = nil
  var preferred: String? = nil
  var metadataOnly = false
  @State private var history: [String] = []
  @State private var historyError = false
  @State private var selectedDomain = ""
  @State private var availableDomains: [String] = []
  private var domain: String? { category ?? (selectedDomain.isEmpty ? nil : selectedDomain) }
  private var historyScope: [String] { domain.map { ["domain",$0] } ?? ["all"] }

  @State private var scope: SearchScope?
  @State private var query = ""
  @State private var term = ""
  @State private var revision = 0
  @State private var reload = 0
  @State private var active: AggregateSearch?
  @State private var rows: [SiteSearchSection] = []
  @State private var group: String?
  @State private var selected: (site: InstalledSite, item: SiteWork)?
  @State private var choosing = false
  @State private var excluded = Set<String>()
  @State private var saving = false
  @State private var status: String?

  var body: some View {
    Group {
      if let selected, let library = InstalledSources.library {
        if metadataOnly {
          ReferenceDetailPage(session: session, library: library, site: selected.site, id: selected.item.id, tr: tr) { self.selected = nil }
        } else { SiteDetails(session: session, library: library, site: selected.site, workId: selected.item.id,
                    preview: selected.item, locale: locale, incognito: incognito, tr: tr) {
          self.selected = nil
        } }
      } else {
        #if os(macOS)
        desktopBody
        #else
        VStack(alignment: .leading) {
          HStack {
            Button(tr("返回")) {
              if group != nil { group = nil } else { back() }
            }
            if let group, let row = rows.first(where: { $0.id == group }) {
              Text(row.site.name ?? row.id).font(.headline)
            } else {
              TextField(tr("搜索"), text: $query).onSubmit { submit() }
                .accessibilityIdentifier("aggregate-keyword")
              Button(tr("搜索")) { submit() }.accessibilityIdentifier("aggregate-submit").disabled(scope == nil)
              if category == nil { Button(tr("站点")) { excluded = scope?.excluded ?? []; choosing = true }.disabled(scope == nil) }
            }
          }.padding(.horizontal)
          if group == nil && !metadataOnly {
            HStack {
              if #available(iOS 16.0, macOS 13.0, *) {
                PasteButton(payloadType: String.self) { values in
                  guard let text = values.first?.trimmingCharacters(in: .whitespacesAndNewlines), !text.isEmpty else { return }
                  query = text
                  submit()
                }.disabled(scope == nil)
              }
              if category == nil && !availableDomains.isEmpty {
                Picker(tr("内容分类"), selection: $selectedDomain) {
                  Text(tr("全部分类")).tag("")
                  ForEach(availableDomains,id: \.self) { value in Text(tr(appleCategoryOptions.first { $0.id == value }?.label ?? value)).tag(value) }
                }
                .pickerStyle(.menu)
                .accessibilityIdentifier("aggregate-domain")
                .onChange(of: selectedDomain) { _ in
                  scope = nil
                  rows = []
                  term = ""
                  query = ""
                  history = []
                  revision += 1
                  reload += 1
                }
              }
            }.padding(.horizontal)
          }
          if historyError { Text(tr("保存失败，请重试")).padding(.horizontal) }
          if let status {
            Text(tr(status)).padding(.horizontal)
            if scope == nil { Button(tr("重试")) { reload += 1 } }
          } else if scope == nil { ProgressView() }
          List {
            if group == nil && !metadataOnly && query.isEmpty && !history.isEmpty {
              Section(header: Text(tr("搜索历史"))) {
                ForEach(history,id: \.self) { word in
                  HStack {
                    Button(word) { query = word; submit() }
                    Spacer()
                    Button(role: .destructive) { editHistory(.remove(term: word)) } label: {
                      Image(systemName: "trash").accessibilityLabel(tr("删除") + " " + word)
                    }
                  }.buttonStyle(.borderless)
                }
                Button(tr("清空"),role: .destructive) { editHistory(.clear) }
              }
            }
            ForEach(rows.filter { group == nil || $0.id == group }) { row in
              Section(header: Text(row.site.name ?? row.site.key)) {
                ForEach(row.items) { item in
                  if metadataOnly ? row.site.metadataDetail : row.site.detail { Button(item.title) { selected = (row.site, item) } }
                  else { Text(item.title) }
                }
                if row.busy { ProgressView() }
                else if let error = row.error {
                  Text(tr(siteMessage(error)))
                  Button(tr("重试")) { Task { await active?.more(site: row.id) } }
                } else if row.hasNext && group == nil && rows.count > 1 {
                  Button(tr("查看全部结果")) { group = row.id }
                    .accessibilityHint(row.site.name ?? row.id)
                    .accessibilityIdentifier("results:" + row.id)
                } else if row.hasNext {
                  Button(tr("加载更多")) { Task { await active?.more(site: row.id) } }
                } else if row.items.isEmpty { Text(tr("暂无内容")) }
              }
            }
            if scope != nil && !term.isEmpty && rows.isEmpty { Text(tr("暂无内容")) }
          }
        }
        #endif
      }
    }.task(id: reload) {
      do {
        guard let library = InstalledSources.library else { throw SiteReadError.malformed }
        if category == nil && !metadataOnly {
          let all = try await session.searchScope(library, preferred: preferred)
          try Task.checkCancellation()
          let available = Set(all.sites.compactMap(\.category))
          let known = appleCategoryOptions.map(\.id)
          availableDomains = known.filter(available.contains) + available.subtracting(known).sorted()
        }
        let next = try await session.searchScope(library, category: domain, preferred: preferred, metadataOnly: metadataOnly)
        try Task.checkCancellation()
        scope = next
        if !metadataOnly {
          let saved = try await session.searchHistory(historyScope)
          try Task.checkCancellation()
          history = saved
        }
        if !initialKeyword.isEmpty && term.isEmpty { query = initialKeyword; submit() }
        status = nil
      } catch { if !Task.isCancelled { status = "站点加载失败，请重试" } }
    }.task(id: revision) {
      guard let library = InstalledSources.library, let scope, !term.isEmpty else { return }
      let batch = AggregateSearch(session: session, library: library, keyword: term, scope: scope)
      active = batch
      await batch.start()
      for await snapshot in batch.updates {
        guard !Task.isCancelled, active === batch else { break }
        rows = snapshot
      }
      await batch.close()
      if active === batch { active = nil }
    }
    .sheet(isPresented: $choosing) {
      VStack(alignment: .leading) {
        Text(tr("站点")).font(.headline)
        List(scope?.sites ?? []) { site in
          Toggle(site.name ?? site.key, isOn: Binding(get: { !excluded.contains(site.key) }, set: { include in
            if include { excluded.remove(site.key) } else { excluded.insert(site.key) }
          }))
        }
        if let status { Text(tr(status)) }
        HStack {
          Button(tr("取消")) { choosing = false }
          Spacer()
          Button(tr("应用")) {
            guard !saving else { return }
            saving = true
            Task {
              defer { saving = false }
              do {
                guard let library = InstalledSources.library else { throw SiteReadError.malformed }
                try await session.setSearchExcluded(excluded)
                scope = try await session.searchScope(library,category: domain,preferred: preferred,metadataOnly: metadataOnly)
                status = nil
                choosing = false
                rows = []
                revision += 1
              } catch { status = "保存失败，请重试" }
            }
          }
        }
      }.padding().disabled(saving).interactiveDismissDisabled(saving)
    }
  }

  #if os(macOS)
  @ViewBuilder private var desktopBody: some View {
    ScrollView {
      VStack(alignment: .leading, spacing: 18) {
        if let group, let row = rows.first(where: { $0.id == group }) {
          DesktopPageHeader(row.site.name ?? row.id, subtitle: tr("该站点的全部搜索结果"),
                            symbol: "text.magnifyingglass") {
            Button(tr("返回搜索")) { self.group = nil }
              .buttonStyle(.desktopSecondary)
          }
        } else {
          DesktopPageHeader(tr("搜索"), subtitle: tr("跨站聚合搜索，结果按站点分组"),
                            symbol: "magnifyingglass")
        }

        DesktopSearchField(placeholder: tr("搜索作品、标签、链接或番号"), text: $query,
                           submitTitle: tr("搜索")) {
          submit()
        }
        .accessibilityIdentifier("aggregate-keyword")

        HStack(spacing: 10) {
          if group == nil && category == nil && !availableDomains.isEmpty {
            DesktopMenuPicker(
              title: tr("内容分类"),
              value: selectedDomain,
              options: [DesktopMenuOption(id: "", label: tr("全部分类"))]
                + availableDomains.map { value in
                  DesktopMenuOption(id: value,
                                    label: tr(appleCategoryOptions.first { $0.id == value }?.label ?? value))
                },
              choose: { value in
                selectedDomain = value
                domainChanged()
              }
            )
            .accessibilityIdentifier("aggregate-domain")
          }
          Button(tr("粘贴")) {
            guard let text = NSPasteboard.general.string(forType: .string)?
              .trimmingCharacters(in: .whitespacesAndNewlines), !text.isEmpty else { return }
            query = text
            submit()
          }
          .buttonStyle(.desktopSecondary)
          if group == nil && category == nil {
            Button(tr("选择站点")) { excluded = scope?.excluded ?? []; choosing = true }
              .buttonStyle(.desktopSecondary)
              .disabled(scope == nil)
          }
          if let status {
            Text(tr(status)).font(.caption).foregroundStyle(.red)
            if scope == nil {
              Button(tr("重试")) { reload += 1 }
                .buttonStyle(.desktopSecondary)
            }
          }
          Spacer()
          if !rows.isEmpty {
            Text(tr("{value0} 个站点结果")
              .replacingOccurrences(of: "{value0}", with: String(rows.reduce(0) { $0 + $1.items.count })))
              .font(.caption)
              .foregroundStyle(.secondary)
          }
        }

        if historyError {
          Text(tr("保存失败，请重试")).font(.caption).foregroundStyle(.red)
        }

        if group == nil && !metadataOnly && query.isEmpty && !history.isEmpty {
          searchHistoryCard
        }

        if scope == nil && status == nil {
          HStack {
            Spacer()
            ProgressView()
            Spacer()
          }
          .padding(.vertical, 60)
        } else if rows.isEmpty && !term.isEmpty {
          emptyResults
        } else {
          VStack(alignment: .leading, spacing: 20) {
            ForEach(rows.filter { group == nil || $0.id == group }) { row in
              resultGroup(row)
            }
          }
        }
      }
      .frame(maxWidth: 1180, alignment: .leading)
      .padding(.horizontal, 28)
      .padding(.top, 24)
      .padding(.bottom, 40)
      .frame(maxWidth: .infinity, alignment: .top)
    }
  }

  private func domainChanged() {
    scope = nil
    rows = []
    term = ""
    query = ""
    history = []
    revision += 1
    reload += 1
  }

  private var searchHistoryCard: some View {
    VStack(alignment: .leading, spacing: 8) {
      HStack {
        Text(tr("搜索历史"))
          .font(.system(size: 14, weight: .semibold))
        Spacer()
        Button(tr("清空"), role: .destructive) { editHistory(.clear) }
          .buttonStyle(.desktopDestructive)
          .font(.caption)
      }
      ForEach(Array(history.prefix(8)), id: \.self) { word in
        if word != history.prefix(8).first { Divider() }
        HStack(spacing: 10) {
          Image(systemName: "clock.arrow.circlepath")
            .font(.system(size: 11))
            .foregroundStyle(.tertiary)
          Button(word) {
            query = word
            submit()
          }
          .buttonStyle(.plain)
          .font(.system(size: 12))
          Spacer()
          Button {
            editHistory(.remove(term: word))
          } label: {
            Image(systemName: "xmark")
              .font(.system(size: 10, weight: .semibold))
              .foregroundStyle(.tertiary)
          }
          .buttonStyle(.plain)
          .accessibilityLabel(tr("删除") + " " + word)
        }
        .padding(.vertical, 5)
      }
    }
    .padding(14)
    .background(
      RoundedRectangle(cornerRadius: 14, style: .continuous)
        .fill(Color(nsColor: .controlBackgroundColor))
    )
    .overlay(
      RoundedRectangle(cornerRadius: 14, style: .continuous)
        .stroke(Color.primary.opacity(0.07), lineWidth: 1)
    )
  }

  private var emptyResults: some View {
    VStack(spacing: 10) {
      Image(systemName: "magnifyingglass")
        .font(.system(size: 28, weight: .light))
        .foregroundStyle(.secondary)
      Text(tr("暂无内容"))
        .font(.headline)
      Text(tr("换个关键词，或调整搜索范围后重试。"))
        .font(.caption)
        .foregroundStyle(.secondary)
    }
    .frame(maxWidth: .infinity)
    .padding(.vertical, 48)
    .background(
      RoundedRectangle(cornerRadius: 16, style: .continuous)
        .fill(Color(nsColor: .controlBackgroundColor))
    )
  }

  private func resultGroup(_ row: SiteSearchSection) -> some View {
    VStack(alignment: .leading, spacing: 10) {
      HStack(spacing: 8) {
        Text(row.site.name ?? row.site.key)
          .font(.system(size: 15, weight: .semibold, design: .serif))
        if row.busy { ProgressView().controlSize(.small) }
        Spacer()
        if row.hasNext && group == nil && rows.count > 1 {
          Button(tr("查看全部结果")) { group = row.id }
            .buttonStyle(.desktopSecondary)
            .font(.system(size: 11))
            .accessibilityHint(row.site.name ?? row.id)
            .accessibilityIdentifier("results:" + row.id)
        } else if row.hasNext {
          Button(tr("加载更多")) { Task { await active?.more(site: row.id) } }
            .buttonStyle(.desktopSecondary)
            .font(.system(size: 11))
        }
      }
      VStack(spacing: 0) {
        ForEach(row.items) { item in
          resultRow(row, item)
          if item.id != row.items.last?.id { Divider().padding(.leading, 36) }
        }
      }
      .background(
        RoundedRectangle(cornerRadius: 14, style: .continuous)
          .fill(Color(nsColor: .controlBackgroundColor))
      )
      .overlay(
        RoundedRectangle(cornerRadius: 14, style: .continuous)
          .stroke(Color.primary.opacity(0.07), lineWidth: 1)
      )
      if row.items.isEmpty && !row.busy && row.error == nil {
        Text(tr("暂无内容")).font(.caption).foregroundStyle(.secondary)
      }
      if let error = row.error {
        HStack(spacing: 8) {
          Text(tr(siteMessage(error))).font(.caption).foregroundStyle(.secondary)
          Button(tr("重试")) { Task { await active?.more(site: row.id) } }
            .controlSize(.small)
        }
      }
    }
  }

  private func resultRow(_ row: SiteSearchSection, _ item: SiteWork) -> some View {
    let openable = metadataOnly ? row.site.metadataDetail : row.site.detail
    return Button {
      guard openable else { return }
      selected = (row.site, item)
    } label: {
      HStack(spacing: 10) {
        Image(systemName: metadataOnly ? "doc.text" : "book.closed")
          .font(.system(size: 12))
          .foregroundStyle(Color.accentColor)
          .frame(width: 20)
        Text(item.title)
          .font(.system(size: 12))
          .foregroundStyle(openable ? .primary : .secondary)
          .lineLimit(2)
          .multilineTextAlignment(.leading)
        Spacer(minLength: 8)
        if openable {
          Image(systemName: "chevron.right")
            .font(.system(size: 9, weight: .semibold))
            .foregroundStyle(.tertiary)
        }
      }
      .padding(.horizontal, 12)
      .padding(.vertical, 10)
      .contentShape(Rectangle())
    }
    .buttonStyle(.plain)
    .disabled(!openable)
  }
  #endif

  private func editHistory(_ edit: KeywordHistoryEdit) {
    let key = historyScope
    Task {
      do {
        let saved = try await session.searchHistory(key,edit: edit)
        if key == historyScope { history = saved; historyError = false }
      } catch { if key == historyScope { historyError = true } }
    }
  }

  private func submit() {
    guard scope != nil else { return }
    group = nil
    term = query.trimmingCharacters(in: .whitespacesAndNewlines)
    if !metadataOnly && !incognito && !term.isEmpty { editHistory(.remember(term: term)) }
    rows = []
    revision += 1
  }
}
