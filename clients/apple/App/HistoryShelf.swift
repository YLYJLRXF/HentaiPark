import ParkCore
import SwiftUI

@MainActor struct HistoryRowMenu: ViewModifier {
    let enabled: Bool
    let work: LibraryWork
    let session: ProgressSession?
    let offersInteractions: Bool
    let tr: (String) -> String
    let detail: () -> Void
    @State private var removing = false
    @State private var categories = false
    @State private var authors = false
    @State private var interactions = false
    @State private var failed = false
    @State private var busy = false
    @ViewBuilder func body(content: Content) -> some View {
        if enabled, let session {
            content.contextMenu {
                Button(tr("详情"), action: detail)
                if offersInteractions { Button(tr("原站互动")) { interactions = true } }
                Button(tr(work.favorite ? "取消应用内收藏" : "应用内收藏")) {
                    run { try await session.setStoredFavorite(work, enabled: !work.favorite) }
                }
                if work.favorite { Button(tr("设置分类")) { categories = true } }
                Button(tr("屏蔽作品")) { run { try await session.blockHistoryWork(work) } }
                Button(tr("屏蔽作者")) { authors = true }
                Button(tr("移除记录"), role: .destructive) { removing = true }
            }.disabled(busy)
            .alert(tr("移除记录"), isPresented: $removing) {
                Button(tr("取消"), role: .cancel) {}
                Button(tr("移除记录"), role: .destructive) { run { try await session.removeHistory([work]) } }
            } message: { Text(work.title + "\n" + tr("从继续阅读与历史中移除，章节的已读状态会保留。")) }
            .alert(tr("操作失败，请重试"), isPresented: $failed) { Button(tr("确定")) {} }
            .sheet(isPresented: $categories) { DownloadCategorySheet(work: work, session: session, tr: tr, favoriteOnly: true) }
            .sheet(isPresented: $authors) { HistoryAuthors(work: work,session: session,tr: tr) }
            .sheet(isPresented: $interactions) {
                if let library = InstalledSources.library { HistorySiteInteractions(work: work,session: session,library: library,tr: tr) }
            }
        } else { content }
    }
    private func run(_ action: @escaping () async throws -> Void) {
        guard !busy else { return }
        busy = true
        Task {
            defer { busy = false }
            do { try await action() } catch { failed = true }
        }
    }
}

@MainActor private struct HistoryAuthors: View {
    let work: LibraryWork
    let session: ProgressSession
    let tr: (String)->String
    @Environment(\.dismiss) private var dismiss
    @StateObject private var prompt = SitePrompt()
    @State private var authors: [String]?
    @State private var chosen: String?
    @State private var failed = false
    @State private var busy = false
    @State private var revision = 0
    var body: some View {
        VStack(alignment: .leading, spacing: 12) {
            Text(tr("屏蔽作者")).font(.headline)
            Text(work.title)
            if let authors {
                if authors.isEmpty { Text(tr("本站未提供作者信息")) }
                else {
                    Picker(tr("作者"), selection: $chosen) {
                        ForEach(authors,id: \.self) { Text($0).tag(Optional($0)) }
                    }
                }
            } else if !failed { ProgressView() }
            if failed { Button(tr("操作失败，请重试")) { revision += 1 } }
            HStack {
                Button(tr("取消")) { dismiss() }.keyboardShortcut(.cancelAction)
                Spacer()
                Button(tr("确定")) {
                    guard let chosen else { return }
                    busy = true
                    Task {
                        defer { busy = false }
                        do { try await session.blockHistoryWork(work, author: chosen); dismiss() } catch { failed = true }
                    }
                }.keyboardShortcut(.defaultAction).disabled(chosen == nil)
            }
        }.padding().disabled(busy).interactiveDismissDisabled(busy)
        .task(id: revision) {
            failed = false
            do {
                var values = try await session.storedAuthors(work)
                if values.isEmpty, let library = InstalledSources.library,
                   let site = try await session.installedSites(library).first(where: { $0.key == work.source }), site.detail {
                    let item = try await prompt.perform { try await session.siteDetail(library,site:work.source,id:work.workId,confirmation:$0) }
                    values = item.authors ?? []
                }
                try Task.checkCancellation()
                var seen = Set<String>()
                authors = values.map { $0.trimmingCharacters(in:.whitespacesAndNewlines) }.filter { !$0.isEmpty && seen.insert($0).inserted }
                chosen = authors?.first
            } catch { if !Task.isCancelled { failed = true } }
        }.siteConfirmation(prompt,tr:tr)
    }
}

@MainActor private struct HistorySiteInteractions: View {
    let work: LibraryWork
    let session: ProgressSession
    let library: SourceLibrary
    let tr: (String)->String
    @Environment(\.dismiss) private var dismiss
    @State private var interactions: [ProgressSession.Interaction]?
    @State private var error: String?
    @State private var busy = false
    @State private var rating = 3.0
    @State private var reload = 0
    var body: some View {
        VStack(alignment: .leading, spacing: 12) {
            Text(tr("原站互动")).font(.headline); Text(work.title)
            if let interactions {
                ForEach(interactions) { item in
                    if item.type == "rating" {
                        Stepper(value:$rating,in:0.5...5,step:0.5) { Text(tr("原站评分") + " · " + String(rating)) }
                        Button(tr("原站评分")) { update(.rating(stars: rating)) }
                    } else {
                        let active = item.value == .flag(true)
                        Toggle(tr(item.type == "like" ? "原站点赞" : "原站收藏"), isOn: Binding(get: { active },set: { on in
                            update(item.type == "like" ? .like(enabled:on) : .favorite(enabled:on))
                        })).disabled(active && item.canUnset == false)
                    }
                }
            } else if error == nil { ProgressView() }
            if let error {
                Text(tr(error))
                if error != "本站未提供原站互动" { Button(tr("重试")) { reload += 1 } }
            }
            Button(tr("完成")) { dismiss() }.keyboardShortcut(.cancelAction)
        }.padding().disabled(busy).interactiveDismissDisabled(busy)
        .task(id: reload) { await perform(nil) }
    }
    private func update(_ change: SitePreference) { guard !busy else { return }; Task { await perform(change) } }
    private func perform(_ change: SitePreference?) async {
        guard !busy else { return }
        busy = true; error = nil
        defer { busy = false }
        do {
            let next = try await session.siteInteractions(library,work:work,change:change)
            try Task.checkCancellation()
            interactions = next
            if case .number(let value) = next.first(where: { $0.type == "rating" })?.value { rating = NSDecimalNumber(decimal:value).doubleValue }
        } catch SourceFailure.Unsupported { self.error = "本站未提供原站互动" }
        catch { if !Task.isCancelled { self.error = "操作失败，请重试" } }
    }
}

enum HistoryVisible {
    static func filter(_ works: [LibraryWork], source: String?, query: String) -> [LibraryWork] {
        let term = query.trimmingCharacters(in: .whitespacesAndNewlines)
        return works.filter { (source == nil || $0.source == source) && (term.isEmpty || $0.title.localizedCaseInsensitiveContains(term)) }
    }
    static func all(_ ids: Set<LibraryWorkID>, selected: Set<LibraryWorkID>) -> Bool {
        !ids.isEmpty && ids.isSubset(of: selected)
    }
    static func toggleAll(_ ids: Set<LibraryWorkID>, selected: Set<LibraryWorkID>) -> Set<LibraryWorkID> {
        all(ids, selected: selected) ? [] : ids
    }
}

@MainActor struct HistoryShelf: View {
    enum Scope: Hashable, Identifiable {
        case all, domain(String)
        var id: Self { self }
    }
    let session: ProgressSession
    let locale: String
    let incognito: Bool
    let tr: (String) -> String
    let resume: (LibraryWork, String) -> Void
    @Environment(\.dismiss) private var dismiss
    @State private var works = [LibraryWork]()
    @State private var positions = [LibraryWorkID: HistoryPosition]()
    @State private var scope: Scope
    @State private var source: String?
    @State private var sourceDomains = [String: String]()
    @State private var query = ""
    @State private var grid = false
    @State private var loading = true
    @State private var failed = false
    @State private var busy = false
    @State private var selecting = false
    @State private var selected = Set<LibraryWorkID>()
    @State private var target: LibraryWork?
    @State private var removal = [LibraryWork]()
    @State private var confirming = false
    @State private var revision = 0

    init(session: ProgressSession, locale: String, incognito: Bool, tr: @escaping (String) -> String,
         scope: Scope = .all, resume: @escaping (LibraryWork, String) -> Void) {
        self.session = session
        self.locale = locale
        self.incognito = incognito
        self.tr = tr
        self._scope = State(initialValue: scope)
        self.resume = resume
    }

    private func domain(_ work: LibraryWork) -> String? {
        sourceDomains[work.source] ?? appleCategoryOptions.first(where: { $0.id == work.contentDomain })?.id
    }

    private var domainWorks: [LibraryWork] {
        works.filter { work in
            switch scope {
            case .all: return true
            case .domain(let domain): return self.domain(work) == domain
            }
        }
    }

    private var scoped: [LibraryWork] {
        HistoryVisible.filter(domainWorks, source: source, query: "")
    }

    private var visible: [LibraryWork] {
        HistoryVisible.filter(domainWorks, source: source, query: query)
    }

    private func clearSelection() {
        selected.removeAll()
        selecting = false
    }

    private func mark(_ work: LibraryWork) {
        selecting = true
        if !selected.insert(work.libraryID).inserted { selected.remove(work.libraryID) }
    }

    private func propose(_ rows: [LibraryWork]) {
        guard !rows.isEmpty else { return }
        removal = rows
        confirming = true
    }

    var body: some View {
        Group {
            if let work = target {
                StoredSiteDetails(session: session, source: work.source, workId: work.workId, title: work.title,
                                  locale: locale, incognito: incognito, tr: tr, back: { target = nil })
            } else {
                #if os(macOS)
                desktop
                #else
                VStack(alignment: .leading, spacing: 12) {
                    HStack {
                        Button(tr("返回")) { if selecting { clearSelection() } else { dismiss() } }.keyboardShortcut(.cancelAction)
                        Text(tr("浏览历史")).font(.headline)
                        Spacer()
                        if selecting {
                            let ids = Set(visible.map(\.libraryID))
                            let complete = HistoryVisible.all(ids, selected: selected)
                            Button(tr(complete ? "取消全选" : "全选")) {
                                selected = HistoryVisible.toggleAll(ids, selected: selected)
                            }.disabled(ids.isEmpty)
                            Button(tr("取消选择"), action: clearSelection)
                            Button(tr("删除"), role: .destructive) { propose(scoped.filter { selected.contains($0.libraryID) }) }
                                .disabled(selected.isEmpty)
                        } else {
                            Menu(tr("更多")) {
                                Button(tr("批量选择")) { selecting = true }
                                Button(tr(grid ? "切换为列表" : "切换为网格")) {
                                    busy = true
                                    Task {
                                        defer { busy = false }
                                        do { try await session.setHistoryGrid(!grid); grid.toggle() }
                                        catch { failed = true }
                                    }
                                }
                                Button(tr("清空历史"), role: .destructive) { propose(scoped) }.disabled(scoped.isEmpty)
                            }
                        }
                    }
                    Picker(tr("内容范围"), selection: $scope) {
                        Text(tr("全部")).tag(Scope.all)
                        ForEach(appleCategoryOptions.filter { option in
                            scope == .domain(option.id) || works.contains { domain($0) == option.id }
                        }) { option in
                            Text(tr(option.label)).tag(Scope.domain(option.id))
                        }
                    }.pickerStyle(.menu).onChange(of: scope) { _ in source = nil; clearSelection() }
                    Picker(tr("站点"), selection: $source) {
                        Text(tr("全部")).tag(String?.none)
                        ForEach(Array(Set(domainWorks.map(\.source))).sorted(), id: \.self) { key in
                            Text(key).tag(Optional(key))
                        }
                    }.pickerStyle(.menu).onChange(of: source) { _ in clearSelection() }
                    TextField(tr("搜索历史"), text: $query).textFieldStyle(.roundedBorder)
                        .onChange(of: query) { _ in clearSelection() }
                    if failed { Button(tr("操作失败，请重试")) { revision += 1 } }
                    if loading { ProgressView() }
                    else if visible.isEmpty { Text(tr("没有匹配的记录")).foregroundColor(.secondary); Spacer() }
                    else if grid {
                        ScrollView {
                            LazyVGrid(columns: [GridItem(.adaptive(minimum: 140), alignment: .leading)], alignment: .leading, spacing: 14) {
                                ForEach(visible, id: \.libraryID) { work in row(work) }
                            }
                        }
                    } else {
                        List(visible, id: \.libraryID) { work in row(work) }
                    }
                }.padding()
                #endif
            }
        }
        #if os(macOS)
        .frame(minWidth: 760, idealWidth: 900, minHeight: 560, idealHeight: 680)
        #endif
        .disabled(busy)
        .interactiveDismissDisabled(selecting || busy || target != nil)
        .onReceive(NotificationCenter.default.publisher(for: .parkHistoryChanged)) { _ in revision += 1 }
        .task(id: revision) {
            do {
                let rows = try await session.libraryWorks().filter { $0.historyMs != nil }
                let savedPositions = try await session.historyPositionsByWork()
                let layout = try await session.historyGrid()
                var domains = [String: String]()
                if let library = InstalledSources.library, let sites = try? await session.installedSites(library) {
                    for site in sites { domains[site.key] = site.category }
                }
                try Task.checkCancellation()
                sourceDomains = domains; works = rows; positions = savedPositions; grid = layout; failed = false
                selected.formIntersection(rows.map(\.libraryID))
            } catch { if !Task.isCancelled { failed = true } }
            if !Task.isCancelled { loading = false }
        }
        .alert(tr(selecting ? "删除选中的历史记录？" : "清空历史记录？"), isPresented: $confirming) {
            Button(tr("取消"), role: .cancel) { removal.removeAll() }
            Button(tr("删除"), role: .destructive) {
                let snapshot = removal
                busy = true
                Task {
                    defer { busy = false; removal.removeAll() }
                    do { try await session.removeHistory(snapshot); clearSelection() }
                    catch { failed = true }
                }
            }
        } message: {
            Text(tr("从继续阅读与历史中移除，章节的已读状态会保留。") + "\n" + String(removal.count))
        }
    }

    #if os(macOS)
    private var desktop: some View {
        ScrollView {
            VStack(alignment: .leading, spacing: 16) {
                desktopHeader
                desktopFilters

                if failed {
                    HStack(spacing: 10) {
                        Image(systemName: "exclamationmark.triangle")
                            .foregroundStyle(.orange)
                        Text(tr("操作失败，请重试")).font(.system(size: 12))
                        Spacer()
                        Button(tr("重试")) { revision += 1 }
                            .buttonStyle(.desktopSecondary)
                    }
                    .padding(14)
                    .background(Color.orange.opacity(0.08), in: RoundedRectangle(cornerRadius: 12, style: .continuous))
                }

                if loading {
                    ProgressView()
                        .frame(maxWidth: .infinity)
                        .padding(.vertical, 54)
                } else if visible.isEmpty {
                    DesktopEmptyState(
                        symbol: "clock.arrow.circlepath",
                        title: "没有匹配的记录",
                        detail: "打开作品后，浏览记录会显示在这里。",
                        actionTitle: nil,
                        action: nil,
                        tr: tr
                    )
                } else if grid {
                    LazyVGrid(
                        columns: [GridItem(.adaptive(minimum: 150, maximum: 210), spacing: 12, alignment: .top)],
                        alignment: .leading,
                        spacing: 12
                    ) {
                        ForEach(visible, id: \.libraryID) { work in
                            desktopGridCard(work)
                        }
                    }
                } else {
                    LazyVStack(spacing: 8) {
                        ForEach(visible, id: \.libraryID) { work in
                            desktopRow(work)
                        }
                    }
                }
            }
            .frame(maxWidth: 1040, alignment: .leading)
            .padding(.horizontal, 24)
            .padding(.top, 22)
            .padding(.bottom, 28)
            .frame(maxWidth: .infinity, alignment: .top)
        }
    }

    private var desktopHeader: some View {
        HStack(alignment: .top, spacing: 14) {
            Button(tr("返回")) {
                if selecting { clearSelection() } else { dismiss() }
            }
            .buttonStyle(.desktopSecondary)
            .keyboardShortcut(.cancelAction)

            ZStack {
                RoundedRectangle(cornerRadius: 11, style: .continuous)
                    .fill(Color.accentColor.opacity(0.11))
                Image(systemName: "clock.arrow.circlepath")
                    .font(.system(size: 18, weight: .semibold))
                    .foregroundStyle(Color.accentColor)
            }
            .frame(width: 42, height: 42)

            VStack(alignment: .leading, spacing: 3) {
                Text(tr("浏览历史"))
                    .font(.system(size: 27, weight: .semibold, design: .serif))
                Text(tr("最近浏览的作品与阅读进度"))
                    .font(.system(size: 11))
                    .foregroundStyle(.secondary)
            }

            Spacer(minLength: 12)

            if selecting {
                let ids = Set(visible.map(\.libraryID))
                let complete = HistoryVisible.all(ids, selected: selected)
                Button(tr(complete ? "取消全选" : "全选")) {
                    selected = HistoryVisible.toggleAll(ids, selected: selected)
                }
                .buttonStyle(.desktopSecondary)
                .disabled(ids.isEmpty)
                Button(tr("取消选择"), action: clearSelection)
                    .buttonStyle(.desktopSecondary)
                Button(tr("删除"), role: .destructive) {
                    propose(scoped.filter { selected.contains($0.libraryID) })
                }
                .buttonStyle(.desktopDestructive)
                .disabled(selected.isEmpty)
            } else {
                DesktopMenuPicker(
                    title: "",
                    value: tr("更多"),
                    options: [
                        DesktopMenuOption(id: "select", label: tr("批量选择")),
                        DesktopMenuOption(id: "layout", label: tr(grid ? "切换为列表" : "切换为网格")),
                        DesktopMenuOption(id: "clear", label: tr("清空历史"))
                    ],
                    choose: desktopMore
                )
            }
        }
    }

    private var desktopFilters: some View {
        DesktopCard(padding: 14) {
            VStack(alignment: .leading, spacing: 12) {
                DesktopSearchField(placeholder: tr("搜索历史"), text: $query)
                    .onChange(of: query) { _ in clearSelection() }
                HStack(spacing: 10) {
                    DesktopMenuPicker(
                        title: tr("内容范围"),
                        value: scopeLabel,
                        options: scopeOptions,
                        choose: { value in
                            scope = value == "all" ? .all : .domain(value)
                            source = nil
                            clearSelection()
                        }
                    )
                    DesktopMenuPicker(
                        title: tr("站点"),
                        value: source ?? tr("全部"),
                        options: [DesktopMenuOption(id: "", label: tr("全部"))]
                            + sourceOptions.map { DesktopMenuOption(id: $0, label: $0) },
                        choose: { value in
                            source = value.isEmpty ? nil : value
                            clearSelection()
                        }
                    )
                    Spacer()
                    if selecting {
                        DesktopStatusPill(
                            text: tr("已选择 {value0}").replacingOccurrences(of: "{value0}", with: String(selected.count)),
                            color: .accentColor
                        )
                    } else {
                        Text(tr("{value0} 条记录").replacingOccurrences(of: "{value0}", with: String(visible.count)))
                            .font(.system(size: 11))
                            .foregroundStyle(.secondary)
                    }
                }
            }
        }
    }

    private var scopeLabel: String {
        switch scope {
        case .all:
            return tr("全部")
        case .domain(let id):
            return tr(appleCategoryOptions.first { $0.id == id }?.label ?? id)
        }
    }

    private var scopeOptions: [DesktopMenuOption] {
        [DesktopMenuOption(id: "all", label: tr("全部"))]
            + appleCategoryOptions
                .filter { option in
                    scope == .domain(option.id) || works.contains { domain($0) == option.id }
                }
                .map { DesktopMenuOption(id: $0.id, label: tr($0.label)) }
    }

    private var sourceOptions: [String] {
        Array(Set(domainWorks.map(\.source))).sorted()
    }

    private func desktopMore(_ action: String) {
        switch action {
        case "select":
            selecting = true
        case "layout":
            busy = true
            Task {
                defer { busy = false }
                do {
                    try await session.setHistoryGrid(!grid)
                    grid.toggle()
                } catch { failed = true }
            }
        case "clear":
            propose(scoped)
        default:
            break
        }
    }

    private func openHistory(_ work: LibraryWork) {
        if selecting {
            mark(work)
        } else if (grid || work.source == "tavern-session"),
                  let chapter = ProgressSession.historyResumeChapter(work, positions[work.libraryID]) {
            resume(work, chapter)
        } else {
            target = work
        }
    }

    private func desktopRow(_ work: LibraryWork) -> some View {
        let selected = selected.contains(work.libraryID)
        return Button {
            openHistory(work)
        } label: {
            HStack(spacing: 13) {
                ZStack {
                    RoundedRectangle(cornerRadius: 10, style: .continuous)
                        .fill(Color.accentColor.opacity(0.09))
                    if selecting {
                        Image(systemName: selected ? "checkmark.circle.fill" : "circle")
                            .font(.system(size: 19, weight: .medium))
                            .foregroundStyle(selected ? Color.accentColor : Color.secondary)
                    } else {
                        Image(systemName: historyMediaSymbol(work.media))
                            .font(.system(size: 18, weight: .medium))
                            .foregroundStyle(Color.accentColor)
                    }
                }
                .frame(width: 42, height: 42)

                VStack(alignment: .leading, spacing: 4) {
                    Text(work.title)
                        .font(.system(size: 13, weight: .semibold))
                        .foregroundStyle(.primary)
                        .lineLimit(2)
                        .multilineTextAlignment(.leading)
                    HStack(spacing: 7) {
                        Text(work.source)
                        if let domain = domain(work),
                           let label = appleCategoryOptions.first(where: { $0.id == domain })?.label {
                            Text("·")
                            Text(tr(label))
                        }
                    }
                    .font(.system(size: 11))
                    .foregroundStyle(.secondary)
                    .lineLimit(1)
                }
                Spacer(minLength: 12)
                if work.favorite {
                    Image(systemName: "heart.fill")
                        .font(.system(size: 11))
                        .foregroundStyle(Color.accentColor)
                }
                if !selecting {
                    Image(systemName: "chevron.right")
                        .font(.system(size: 10, weight: .bold))
                        .foregroundStyle(.tertiary)
                }
            }
            .padding(.horizontal, 14)
            .frame(minHeight: 68)
            .contentShape(Rectangle())
        }
        .buttonStyle(.plain)
        .background(Color(nsColor: .controlBackgroundColor))
        .clipShape(RoundedRectangle(cornerRadius: 13, style: .continuous))
        .overlay(
            RoundedRectangle(cornerRadius: 13, style: .continuous)
                .stroke(selected && selecting ? Color.accentColor.opacity(0.4) : Color.primary.opacity(0.07), lineWidth: 1)
        )
        .contextMenu {
            if !selecting, let chapter = ProgressSession.historyResumeChapter(work, positions[work.libraryID]) {
                Button(tr("继续")) { resume(work, chapter) }
            }
            Button(tr("批量选择")) { mark(work) }
        }
        .accessibilityLabel(Text(work.title))
        .accessibilityAddTraits(selected ? [.isSelected] : [])
    }

    private func desktopGridCard(_ work: LibraryWork) -> some View {
        let selected = selected.contains(work.libraryID)
        return Button {
            openHistory(work)
        } label: {
            VStack(alignment: .leading, spacing: 0) {
                ZStack {
                    RoundedRectangle(cornerRadius: 11, style: .continuous)
                        .fill(Color.accentColor.opacity(0.08))
                    if selecting {
                        Image(systemName: selected ? "checkmark.circle.fill" : "circle")
                            .font(.system(size: 26, weight: .medium))
                            .foregroundStyle(selected ? Color.accentColor : Color.secondary)
                    } else {
                        Image(systemName: historyMediaSymbol(work.media))
                            .font(.system(size: 30, weight: .light))
                            .foregroundStyle(Color.accentColor.opacity(0.85))
                    }
                }
                .frame(maxWidth: .infinity)
                .frame(height: 108)

                Text(work.title)
                    .font(.system(size: 12, weight: .medium))
                    .foregroundStyle(.primary)
                    .lineLimit(2)
                    .multilineTextAlignment(.leading)
                    .frame(maxWidth: .infinity, alignment: .leading)
                    .padding(.top, 9)
                Text(work.source)
                    .font(.system(size: 10))
                    .foregroundStyle(.secondary)
                    .lineLimit(1)
                    .padding(.top, 2)
            }
            .padding(10)
            .background(Color(nsColor: .controlBackgroundColor))
            .clipShape(RoundedRectangle(cornerRadius: 13, style: .continuous))
            .overlay(
                RoundedRectangle(cornerRadius: 13, style: .continuous)
                    .stroke(selected && selecting ? Color.accentColor.opacity(0.4) : Color.primary.opacity(0.07), lineWidth: 1)
            )
            .contentShape(Rectangle())
        }
        .buttonStyle(.plain)
        .contextMenu { Button(tr("批量选择")) { mark(work) } }
        .accessibilityLabel(Text(work.title))
        .accessibilityAddTraits(selected ? [.isSelected] : [])
    }

    private func historyMediaSymbol(_ media: String) -> String {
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

    private func row(_ work: LibraryWork) -> some View {
        let chapter = ProgressSession.historyResumeChapter(work, positions[work.libraryID])
        return HStack {
            Button {
                if selecting { mark(work) }
                else if (grid || work.source == "tavern-session"), let chapter { resume(work, chapter) }
                else { target = work }
            } label: {
              HStack {
                if selecting { Image(systemName: selected.contains(work.libraryID) ? "checkmark.circle.fill" : "circle") }
                VStack(alignment: .leading) {
                    Text(work.title)
                    Text(work.source).font(.caption).foregroundColor(.secondary)
                }
                Spacer()
              }.contentShape(Rectangle())
            }
            .buttonStyle(.plain)
            .accessibilityLabel(Text(work.title))
            .accessibilityAddTraits(selected.contains(work.libraryID) ? [.isSelected] : [])
            if !grid && !selecting, let chapter {
                Button { resume(work, chapter) } label: { Image(systemName: "play.circle") }
                    .buttonStyle(.borderless).accessibilityLabel(Text(tr("继续")))
            }
        }
        .contextMenu {
            Button(tr("批量选择")) { mark(work) }
            if !selecting && work.source != "tavern-session" { Button(tr("详情")) { target = work } }
        }
    }
}
