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
  @State private var historyEpoch=UUID()
  @State private var initialConsumed=false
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
  @State private var suggestedRoute:(site:InstalledSite,word:String)?
  private struct WorkChoice:Identifiable{
    let site:InstalledSite
    let work:String
    var id:[String]{[site.key,work]}
  }
  @State private var direct:WorkChoice?
  @State private var choices:[WorkChoice]=[]
  @State private var choicesFor:[String]=[]
  @State private var referenceError=false
  private var referenceKey:[String]{
    let word=query.trimmingCharacters(in:.whitespacesAndNewlines)
    guard !metadataOnly,!word.isEmpty,group==nil,direct==nil,suggestedRoute==nil,selected==nil else{return []}
    return [word,domain ?? "",locale]
  }
  @State private var suggestions:[String:[SiteQuerySuggestion]]=[:]
  @State private var suggestionsFor:[String]=[]
  @FocusState private var queryFocused:Bool
  private var suggestionSites:[InstalledSite]{
    guard let scope,!metadataOnly else{return []}
    return scope.sites.filter{$0.searchSuggestions && !scope.excluded.contains($0.key)}
  }
  private var suggestionKey:[String]{
    guard queryFocused,suggestedRoute==nil,selected==nil,group==nil else{return []}
    let word=query.trimmingCharacters(in:.whitespacesAndNewlines)
    guard !word.isEmpty else{return []}
    return [word,locale]+suggestionSites.map(\.key)
  }
  @State private var choosing = false
  @State private var excluded = Set<String>()
  @State private var saving = false
  @State private var revealBlocked=false
  @State private var hidePreviews=false
  @State private var translatePrompt=false
  @State private var translatedWords:[String]=[]
  @State private var confirmReveal=false
  @State private var status: String?

  var body: some View {
    Group {
      if let direct,let library=InstalledSources.library {
        SiteDetails(session:session,library:library,site:direct.site,workId:direct.work,preview:nil,locale:locale,incognito:incognito,tr:tr){self.direct=nil}
      }else if let target=suggestedRoute,let library=InstalledSources.library {
        SourceResults(session:session,library:library,site:target.site,locale:locale,incognito:incognito,tr:tr,
                      startingTag:DetailSearchTag(name:target.word),close:{suggestedRoute=nil})
          .id([target.site.key,target.word])
      }else if let selected, let library = InstalledSources.library {
        if metadataOnly {
          ReferenceDetailPage(session: session, library: library, site: selected.site, id: selected.item.id, locale:locale,incognito:incognito,domain:domain,tr: tr) { self.selected = nil }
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
              TextField(tr("搜索"), text: $query).focused($queryFocused).onSubmit { submit() }
                .accessibilityIdentifier("aggregate-keyword")
              Button(tr("搜索")) { submit() }.accessibilityIdentifier("aggregate-submit").disabled(scope == nil)
              if metadataOnly && (!query.isEmpty || !term.isEmpty) {
                Button(tr("清空")){query="";term="";group=nil;rows=[];initialConsumed=true;revision+=1}
                  .accessibilityIdentifier("reference-clear-search")
              }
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
                .onChange(of: selectedDomain) { _ in domainChanged() }
              }
            }.padding(.horizontal)
          }
          if historyError && !incognito {
            HStack {Text(tr("保存失败，请重试"));Button(tr("重试")){editHistory(.read)}}.padding(.horizontal)
          }
          if !metadataOnly,scope != nil {
            HStack { resultControls }.padding(.horizontal)
          }
          if let status {
            Text(tr(status)).padding(.horizontal)
            if scope == nil { Button(tr("重试")) { reload += 1 } }
            else if referenceError{Button(tr("重试")){statusReset();revision+=1}}
          } else if scope == nil { ProgressView() }
          List {
            searchMatches
            if group == nil && !incognito && !metadataOnly && query.isEmpty && !history.isEmpty {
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
                let visible=row.items.filter{!hidePreviews || !$0.onlyPreviews}
                ForEach(visible) { item in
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
                } else if visible.isEmpty { Text(tr("暂无内容")) }
              }
            }
            if scope != nil && !term.isEmpty && rows.isEmpty { Text(tr("暂无内容")) }
          }
        }
        #endif
      }
    }.task(id:referenceKey){
      let key=referenceKey;choices=[];choicesFor=[]
      guard let word=key.first,let lib=InstalledSources.library else{return}
      do{
        let matches=try await session.recognizedSearchWorks(lib,keyword:word,category:domain,linksOnly:false)
        try Task.checkCancellation();guard key==referenceKey else{return}
        choices=matches.map{WorkChoice(site:$0.0,work:$0.1)};choicesFor=key
      }catch{}
    }.task(id:suggestionKey){
      let key=suggestionKey;suggestions=[:];suggestionsFor=key
      guard key.count>2,let library=InstalledSources.library,let word=key.first else{return}
      do{try await Task.sleep(nanoseconds:300_000_000)}catch{return}
      let sites=suggestionSites
      // At most four active suggestion requests. One failing site does not remove another's rows.
      for i in stride(from:0,to:sites.count,by:4){
        await withTaskGroup(of:(String,[SiteQuerySuggestion]).self){g in
          for source in sites[i..<min(i+4,sites.count)]{
            g.addTask{[session,locale] in
              let value=(try? await session.querySuggestions(library,site:source,keyword:word,locale:locale)) ?? []
              return (source.key,value)
            }
          }
          for await (source,value) in g{
            guard !Task.isCancelled,key==suggestionKey else{g.cancelAll();return}
            suggestions[source]=value
          }
        }
        if Task.isCancelled || key != suggestionKey{return}
      }
    }.onChange(of:incognito){_ in
      historyEpoch=UUID();history=[];historyError=false;initialConsumed=true
      queryFocused=false;suggestions=[:];suggestedRoute=nil;selected=nil
      choices=[];choicesFor=[];direct=nil
      translatedWords=[];translatePrompt=false
      revealBlocked=false;hidePreviews=false
      query="";term="";rows=[];group=nil;revision+=1;reload+=1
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
        if !metadataOnly && !incognito {
          let key=historyScope, stamp=historyEpoch
          do {
            let saved=try await session.searchHistory(key)
            try Task.checkCancellation()
            if stamp==historyEpoch && key==historyScope {history=saved;historyError=false}
          }catch {
            try Task.checkCancellation()
            if stamp==historyEpoch && key==historyScope {historyError=true}
          }
        }
        if !initialConsumed && !initialKeyword.isEmpty && term.isEmpty { initialConsumed=true;query = initialKeyword; submit() }
        status = nil
      } catch { if !Task.isCancelled { status = "站点加载失败，请重试" } }
    }.task(id: revision) {
      guard let library = InstalledSources.library, let scope, !term.isEmpty else { return }
      if translatedWords.isEmpty && !metadataOnly {
        let word=term,key=referenceKey
        // Pure manifest lookup happens before an ordinary search can transmit a recognized work URL.
        do {
          let matches=try await session.recognizedSearchWorks(library,keyword:word,category:domain,linksOnly:true)
          try Task.checkCancellation();guard term==word else{return}
          if !matches.isEmpty{
            active=nil;rows=[];term=""
            let found=matches.map{WorkChoice(site:$0.0,work:$0.1)}
            if found.count==1{direct=found[0]}else{choices=found;choicesFor=key}
            return
          }
        }catch {if !Task.isCancelled{referenceError=true;status="站点加载失败，请重试"};return}
      }
      let batch = AggregateSearch(session: session, library: library, keyword: term, scope: scope,revealBlocked:revealBlocked && !metadataOnly,translatedKeywords:translatedWords)
      active = batch
      await batch.start()
      for await snapshot in batch.updates {
        guard !Task.isCancelled, active === batch else { break }
        rows = snapshot
      }
      await batch.close()
      if active === batch { active = nil }
    }
    .alert(tr("内容已屏蔽"),isPresented:$confirmReveal){
      Button(tr("取消"),role:.cancel){};Button(tr("继续")){setReveal(true)}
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
    .sheet(isPresented:$translatePrompt){
      SearchTranslationPanel(session:session,library:InstalledSources.library,original:query.trimmingCharacters(in:.whitespacesAndNewlines),tr:tr,
                             close:{translatePrompt=false},accepted:{words in translatePrompt=false;submit(translations:words)})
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
                           submitTitle: tr("搜索"), queryFocus: $queryFocused) {
          submit()
        }
        .accessibilityIdentifier("aggregate-keyword")

        HStack(spacing: 10) {
          if group == nil && !metadataOnly && category == nil && !availableDomains.isEmpty {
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
          if metadataOnly && (!query.isEmpty || !term.isEmpty) {
            Button(tr("清空")) {
              query = ""
              term = ""
              group = nil
              rows = []
              initialConsumed = true
              revision += 1
            }
            .buttonStyle(.desktopSecondary)
            .accessibilityIdentifier("reference-clear-search")
          } else if !metadataOnly {
            pasteButton
          }
          if !metadataOnly && scope != nil {
            resultControls
              .buttonStyle(.desktopSecondary)
          }
          if group == nil && category == nil {
            Button(tr("选择站点")) { excluded = scope?.excluded ?? []; choosing = true }
              .buttonStyle(.desktopSecondary)
              .disabled(scope == nil)
          }
          Spacer()
        }

        HStack {
          if let status {
            Text(tr(status)).font(.caption).foregroundStyle(.red)
            if scope == nil {
              Button(tr("重试")) { reload += 1 }
                .buttonStyle(.desktopSecondary)
            } else if referenceError {
              Button(tr("重试")) { statusReset(); revision += 1 }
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

        if historyError && !incognito {
          HStack {
            Text(tr("保存失败，请重试")).font(.caption).foregroundStyle(.red)
            Button(tr("重试")) { editHistory(.read) }.buttonStyle(.desktopSecondary)
          }
        }

        searchMatches

        if group == nil && !incognito && !metadataOnly && query.isEmpty && !history.isEmpty {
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

  private var pasteButton: some View {
    Button(tr("粘贴")) {
      guard let text = NSPasteboard.general.string(forType: .string)?
        .trimmingCharacters(in: .whitespacesAndNewlines), !text.isEmpty else { return }
      query = text
      submit()
    }
    .buttonStyle(.desktopSecondary)
    .disabled(scope == nil)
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
    let visible = row.items.filter { !hidePreviews || !$0.onlyPreviews }
    return VStack(alignment: .leading, spacing: 10) {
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
        ForEach(visible) { item in
          resultRow(row, item)
          if item.id != visible.last?.id { Divider().padding(.leading, 36) }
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
      if visible.isEmpty && !row.busy && row.error == nil {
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

  @ViewBuilder private var searchMatches: some View {
    if !referenceKey.isEmpty,choicesFor==referenceKey,!choices.isEmpty {
      Section(header:Text(tr("选择作品"))){
        ForEach(choices){hit in Button((hit.site.name ?? hit.site.key)+"  "+hit.work){queryFocused=false;direct=hit}}
      }
    }
    if !suggestionKey.isEmpty && suggestionsFor==suggestionKey {
      ForEach(suggestionSites){source in
        if let words=suggestions[source.key],!words.isEmpty{
          Section(header:Text(source.name ?? source.key)){
            ForEach(words,id:\.keyword){suggestion in
              Button {
                queryFocused=false;suggestions=[:];suggestedRoute=(source,suggestion.keyword)
              } label: {
                VStack(alignment:.leading){Text(suggestion.label);if !suggestion.subtitle.isEmpty {Text(suggestion.subtitle).font(.caption).foregroundStyle(.secondary)}}
              }
            }
          }
        }
      }
    }
  }

  @ViewBuilder private var resultControls: some View {
    Menu(tr("筛选")){
      Button(tr(revealBlocked ? "隐藏被过滤内容":"显示被过滤内容")){
        if revealBlocked {setReveal(false)}else{confirmReveal=true}
      }
      Button(tr(hidePreviews ? "显示预览内容":"隐藏预览内容")){hidePreviews.toggle()}
    }.accessibilityIdentifier("aggregate-result-visibility")
    if group==nil {
      Button(tr("多语言搜索")){queryFocused=false;translatePrompt=true}
        .disabled(query.trimmingCharacters(in:.whitespacesAndNewlines).isEmpty)
    }
  }

  private func domainChanged() {
    scope = nil
    active = nil
    revealBlocked = false
    hidePreviews = false
    rows = []
    term = ""
    query = ""
    history = []
    revision += 1
    reload += 1
  }

  private func setReveal(_ flag:Bool){
    guard revealBlocked != flag else{return}
    revealBlocked=flag;active=nil;rows=[];revision+=1
  }

  private func editHistory(_ edit: KeywordHistoryEdit) {
    guard !incognito && !metadataOnly else{return}
    let key=historyScope, stamp=historyEpoch
    Task {
      do {
        let saved = try await session.searchHistory(key,edit: edit)
        if stamp==historyEpoch && key == historyScope { history = saved; historyError = false }
      } catch { if stamp==historyEpoch && key == historyScope { historyError = true } }
    }
  }

  private func submit(translations:[String]=[]) {
    guard scope != nil else { return }
    statusReset();active=nil
    translatedWords=translations
    queryFocused=false;suggestions=[:]
    group = nil
    term = query.trimmingCharacters(in: .whitespacesAndNewlines)
    if !metadataOnly && !incognito && !term.isEmpty { editHistory(.remember(term: term)) }
    rows = []
    revision += 1
  }
  private func statusReset(){if referenceError{referenceError=false;status=nil}}
}

@MainActor struct SearchTranslationPanel:View {
  let session:ProgressSession
  let library:SourceLibrary?
  let original:String?
  let tr:(String)->String
  let close:()->Void
  let accepted:([String])->Void
  private let languages=[("zh-CN","简体中文"),("zh-TW","繁體中文"),("en","English"),("ja","日本語"),("ko","한국어"),("es","Español"),("ru","Русский"),("ar","العربية")]
  @State private var selected=Set<String>()
  @State private var ready=false
  @State private var error:String?
  @State private var loadID=0
  @State private var operation:Task<Void,Never>?
  @State private var generation=UUID()
  var body:some View {
    VStack(alignment:.leading){
      HStack{Text(tr(original==nil ? "目标语言":"多语言搜索")).font(.headline);Spacer();Button(tr("取消")){cancel();close()}}
      if let original{
        Text(original).textSelection(.enabled)
        Text(tr("将关键词翻译为所选语言，同时搜索原词和译词并合并结果。")).font(.caption)
        Text(tr("翻译时，所选标题、简介、标签、评论、正文、字幕、弹幕及搜索词会发送给 Google 翻译。已命中当前语言词包的内容不发送；账号凭据、Cookie 和阅读记录不作为翻译数据发送。")).font(.caption).foregroundStyle(.secondary)
      }
      if ready {
        List{
          ForEach(languages.indices,id:\.self){i in
            let opt=languages[i]
            Toggle(opt.1,isOn:Binding(get:{selected.contains(opt.0)},set:{on in if on{selected.insert(opt.0)}else{selected.remove(opt.0)}}))
          }
        }.disabled(operation != nil)
        if let error {Text(tr(error)).foregroundStyle(.secondary)}
        Button(tr(original==nil ? "保存":"多语言搜索")){apply()}
          .disabled(operation != nil || (original != nil && (selected.isEmpty || original?.isEmpty==true || library==nil)))
        if operation != nil {ProgressView()}
      }else if let error { Text(tr(error));Button(tr("重试")){self.error=nil;loadID+=1} }
      else{ProgressView()}
    }.padding().task(id:loadID){
      do{let words=try await session.searchTranslationTargets();try Task.checkCancellation();selected=Set(words);ready=true}
      catch{if !Task.isCancelled{self.error="保存失败，请重试"}}
    }.onDisappear{cancel()}
  }
  private func cancel(){generation=UUID();operation?.cancel();operation=nil}
  private func apply(){
    guard ready,operation==nil else{return}
    let targets=languages.map{$0.0}.filter(selected.contains)
    let ticket=UUID();generation=ticket;error=nil
    operation=Task{
      defer{if ticket==generation{operation=nil}}
      do{
        try await session.setSearchTranslationTargets(targets);try Task.checkCancellation()
        guard let original else{close();return}
        guard let library else{throw SiteReadError.malformed}
        var words:[String]=[]
        // A failed language does not discard other translations. Scope stays inside this sheet.
        for target in targets{
          try Task.checkCancellation()
          if let result=try? await session.translateTag(original,locale:target,library:library){
            let word=result.trimmingCharacters(in:.whitespacesAndNewlines)
            if !word.isEmpty{words.append(word)}
          }
        }
        try Task.checkCancellation()
        guard !words.isEmpty else{throw SiteReadError.malformed}
        var seen=Set([original.lowercased()])
        let unique=words.filter{seen.insert($0.lowercased()).inserted}
        if ticket==generation{accepted(unique)}
      }catch{if !Task.isCancelled,ticket==generation{self.error=original==nil ? "保存失败，请重试":"翻译失败，请重试"}}
    }
  }
}
