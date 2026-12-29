"""只解析固定 HTML、两份编译后 CSS 和离线预览，不启动浏览器或连接任何程序。"""
from pathlib import Path
import re
from lxml import html
import tinycss2 as css
from cssselect2 import ElementWrapper, compile_selector_list

base = Path(__file__).resolve().parent
build = base.parent / "build"
count = 0

# 断言可在禁用 Python 自带 assert 的环境继续生效。
def check(value, name):
    global count
    if not value:
        raise ValueError(name)
    count += 1

# 仅为静态选择器匹配展开本主题里的嵌套。把动态伪类替换为测试标记，保留原有优先级。
def rules(tokens, parent=None):
    for rule in tokens:
        if rule.type == "error":
            raise ValueError(rule.message)
        if rule.type == "at-rule":
            query = css.serialize(rule.prelude)
            if rule.lower_at_keyword != "media":
                raise ValueError(query)
            if "forced-colors: none" in query:
                yield from rules(css.parse_blocks_contents(rule.content, skip_whitespace=True, skip_comments=True))
            continue
        if rule.type != "qualified-rule":
            continue
        selector = css.serialize(rule.prelude).strip()
        if parent:
            selector = selector.replace("&", ":is("+parent+")")
        selector = re.sub(r":hover\b", "[data-test-hover]", selector)
        selector = re.sub(r":focus-visible\b", "[data-test-focus]", selector)
        children = css.parse_blocks_contents(rule.content, skip_whitespace=True, skip_comments=True)
        fields = [(d.name, css.serialize(d.value).strip(), d.important) for d in children if d.type=="declaration"]
        if fields:
            for s in compile_selector_list(selector):
                yield s,fields
        yield from rules(children, selector)

# 用固定布局重现旧版浅色背景、禁用、嵌套标签、原生透明按钮和自定义选区。
def fixture(state):
    doc = html.fromstring((base/"fixture.html").read_bytes())
    area = doc.get_element_by_id("contrast")
    area.attrib.pop("hidden",None)
    area.set("data-octane-turn","")
    doc.get_element_by_id("rail").attrib.pop("hidden",None)
    if state in ("hover","focus"):
        for key in ["view","project","undo"]:
            doc.get_element_by_id(key).set("data-test-"+state,"")
    if state == "undo":
        doc.get_element_by_id("undo").attrib.pop("disabled",None)
    if state == "single":
        doc.get_element_by_id("undo").drop_tree()
    if state == "aria":
        doc.get_element_by_id("undo").attrib.pop("disabled",None)
        doc.get_element_by_id("undo").set("aria-disabled","true")
    if state == "below":
        doc.get_element_by_id("rail").set("data-composer-rail-placement","below")
    # 这些节点只在内存中出现，用于验证排除规则及输入框的拖选。
    area.append(html.fragment_fromstring('''<section>
        <div data-diffs><span id="diff">diff</span></div>
        <div class="monaco-editor"><span id="monaco">editor</span></div>
        <div data-codex-terminal><span id="terminal">terminal</span></div>
        <div data-codex-approval-surface><button id="approval">approve</button><p class="markdown" id="permission">access</p></div>
        <div class="markdown"><p id="normal">hello <a id="link">link</a><code id="inline">code</code></p></div>
        <button id="other">other button</button>
        <div data-composer-body><textarea id="draft"></textarea></div>
    </section>'''))
    # 以固定数据分别覆盖空值、满值、低额度和双段，替换本地化标签来检查选择器不依赖文字。
    context=doc.get_element_by_id("context")
    context.getparent().set("aria-label","Context usage" if state=="hover" else "上下文用量")
    quota=doc.get_element_by_id("quota")
    progress=doc.get_element_by_id("quotaProgress")
    context_progress=doc.get_element_by_id("contextProgress")
    if state in ("single","aria"):
        amount=0 if state=="single" else 100
        for arc in (progress,context_progress):
            arc.set("stroke-dashoffset",str(100-amount))
            arc.set("opacity","0" if amount==0 else "1")
    if state=="focus":
        progress.set("class","low-example")
        progress.set("stroke-dashoffset","94")
        quota.set("data-reduced-motion","true")
    if state=="below":
        doc.get_element_by_id("quotaTrack").set("stroke","var(--color-usage-reserve-track)")
        quota.attrib.pop("data-reduced-motion",None)
    if state=="hover":
        progress.getparent().set("data-muted","true")
        extra=html.fragment_fromstring('''<g data-hovered="true" class="segment-example plan-example">
          <path id="secondTrack" stroke="var(--color-usage-meter-track)" d="M1 0 L10 0"/>
          <g><path id="secondProgress" stroke="currentColor" stroke-dasharray="100" stroke-dashoffset="26" d="M1 0 L10 0"/></g></g>''')
        quota.find("svg").append(extra)
    # 图标有相同的尺寸但结构不同，不允许给这些控件上色。
    area.append(html.fragment_fromstring('''<section>
      <span class="icon-xs text-codex-description" role="img" aria-label="model">
        <svg width="12" height="12" id="plain"><circle stroke="currentColor" id="plainCircle"></circle></svg>
      </span>
      <span class="size-7" data-reduced-motion="true" id="nearbyButton">
        <svg data-no-autosize="true" fill="none"><g><path id="settingsIcon" stroke="currentColor"></path></g></svg>
      </span>
      <svg id="otherRing" width="12" height="12"><circle id="loading" stroke-dasharray="100"></circle></svg>
    </section>'''))
    root = ElementWrapper.from_html_root(doc)
    return root

# 只检查花境提交的明确声明。这里不模拟渲染、鼠标事件或浏览器的逐像素合成。
def verify(key):
    source = (build/(key+".css")).read_text(encoding="utf-8-sig")
    selectors = list(rules(css.parse_stylesheet(source, skip_whitespace=True, skip_comments=True)))
    for state in ("normal","hover","focus","undo","single","aria","below"):
        root = fixture(state)
        data = {}
        for element in root.iter_subtree():
            for seq,(sel,fields) in enumerate(selectors):
                if not sel.test(element):
                    continue
                matched = data.setdefault((element.etree_element,sel.pseudo_element),{})
                for name,value,important in fields:
                    priority = (important,sel.specificity,seq)
                    if name not in matched or priority>=matched[name][0]:
                        matched[name]=(priority,value)
        def test(selector, name, expected=None, pseudo=None, strong=True):
            el = root.query(selector)
            if el is None:
                raise ValueError("missing sample: "+selector)
            pair = data.get((el.etree_element,pseudo),{}).get(name)
            ok = pair is None if expected is None else (pair and pair[1]==expected and (pair[0][0] or not strong))
            check(ok, str((key,state,selector,pseudo,name,expected,pair)))
        # 使用与安装包相同的 SVG 图元结构检查颜色和线宽，数据、空弧和预警逻辑归宿主管理。
        test("#context","width","15px")
        test("#context","height","15px")
        test("#context","background-color","var(--hj-ring-base)")
        test("#contextTrack","stroke","var(--hj-ring-track)")
        test("#contextTrack","opacity","1")
        test("#contextProgress","stroke","var(--hj-context-arc)")
        test("#quota","background-color","var(--hj-ring-base)")
        for token,role in [("meter-fill","limit-arc"),("meter-track","ring-track"),("meter-symbol","ink"),
                           ("meter-warning","limit-low"),("reserve","reserve-arc"),("reserve-track","ring-track")]:
            test("#quota","--color-usage-"+token,"var(--hj-"+role+")")
        test("#quotaTrack","stroke-width","2.4")
        test("#quotaProgress","stroke-width","2.8")
        test("#quotaProgress","stroke")
        test("#quotaProgress","color")
        if state=="hover":
            test("#secondTrack","stroke-width","2.4")
            test("#secondProgress","stroke-width","2.8")
            test("#secondProgress","stroke")
            test("[data-muted]","opacity")
        for who in ("#contextProgress","#quotaProgress"):
            for field in ("opacity","display","stroke-dashoffset","stroke-dasharray","transform","animation","pointer-events"):
                test(who,field)
        for who in ("#plain","#plainCircle","#nearbyButton","#settingsIcon","#otherRing","#loading"):
            for field in ("stroke","stroke-width","width","opacity","background-color","--color-usage-meter-fill"):
                test(who,field)
        # 亮暗版均使用同一套语义规则，颜色值和相对亮度由 Verify.cs 独立验证。
        test("[data-composer-utility-rail]","background","var(--hj-control)")
        test("#project","background","var(--hj-hover)" if state=="hover" else "var(--hj-control)")
        for who in ("#project","#machine"):
            test(who,"color","var(--hj-ink)")
            test(who+" span","color","inherit")
            test(who+" svg","color","inherit")
        test(".cumberbatch-content","opacity","1")
        test(".cumberbatch-content","color","var(--hj-soft)")
        test("#draft","color","var(--hj-soft)","placeholder")
        for who in ("[data-user-message-bubble]","#sampleLine","#sampleLine strong","#normal","#inline","#link","#draft",".cumberbatch-content"):
            test(who,"background-color","var(--hj-select)","selection")
            test(who,"color","var(--hj-reverse)","selection")
            test(who,"text-shadow","none","selection")
        test("#view","background","var(--hj-action-hover)" if state=="hover" else "var(--hj-action)")
        test("#view","color","var(--hj-reverse)")
        test("#view span","color","inherit")
        test(".invisible","color","var(--hj-link)")
        test("[data-user-message-bubble]","--color-text-user-message","var(--hj-ink)")
        test("[data-user-message-bubble]","--text-selection-color","var(--hj-reverse)")
        test("[data-user-message-bubble]","--color-background-text-selection","var(--hj-select)")
        if state!="single":
            test("#undo","color","var(--hj-ink)" if state=="undo" else "var(--hj-muted)")
            test("#undo","background","var(--hj-control)")
            if state!="undo":
                test("#undo","opacity","1")
        if state=="focus":
            for who in ("#project","#view"):
                test(who,"outline","2px solid var(--hj-link)")
        for who in ("#diff","#terminal","#monaco","#approval","#permission"):
            test(who,"background-color",None,"selection")
        for who in ("#other","#approval","#wholeCard",".numbers",".add",".del"):
            test(who,"background")
            test(who,"color")
            test(who,"opacity")
        for who in ("#wholeCard","#view","#project"):
            test(who,"pointer-events")
            test(who,"display")
            test(who,"visibility")
    print(key, "CSS OK",len(selectors),"selectors, 7 static states")

# 在离线 DOM 上叠加长记录和内外两层输入框，确认整列只有一层阅读底色。
# 只执行静态选择器匹配，不使用真实页面、浏览器、窗口或性能跟踪接口。
def check_scroll(key):
    doc = html.fromstring((base/"fixture.html").read_bytes())
    pane=doc.xpath('//*[@data-app-shell-main-pane]')[0]
    shell=doc.xpath('//*[@data-composer-surface-variant]')[0]
    shell.set("id","outer")
    inner=html.fragment_fromstring('<div id="inner" class="ComposerSurface-fixture"></div>')
    for child in list(shell):
        inner.append(child)
    shell.append(inner)
    # 以父行、消息正文、用户气泡和行内高亮模拟虚拟列表的重复结构。
    turns=doc.get_element_by_id("feed")
    turns.attrib.pop("hidden",None)
    for unused in ("read","code","contrast"):
        doc.get_element_by_id(unused).drop_tree()
    for n in range(120):
        turns.append(html.fragment_fromstring('''<article data-octane-turn>
          <div data-message-author-role="assistant" class="markdown">
          <p>固定样例 <code>color</code> <strong>说明</strong></p>
          <pre><code><span class="hljs-keyword">return</span> 42</code></pre>
          </div></article>'''))
    root=ElementWrapper.from_html_root(doc)
    src=(build/(key+".css")).read_text(encoding="utf-8-sig")
    # 两个选项都检查完整消息结构，额外核对四个滚动表面的最终颜色是否符合模式。
    for role in ["page","composer","code","accent-bg"]:
        field=re.search(r'--hj-'+role+r':\s*([^;]+);',src).group(1)
        # 正文必须透出整张壁纸，不能回到 2.6 的实色遮挡。
        if key.startswith("full-"):
            check(field.startswith("rgba("),key+" alpha mode")
        else:
            check(field=="transparent" if role=="page" else bool(re.fullmatch(r"#[a-f0-9]{6}",field)),key+" "+role+" background")
    selectors=list(rules(css.parse_stylesheet(src,skip_whitespace=True,skip_comments=True)))
    # 只评估主题主动设置的绘制属性。对话外层、长列表顶部、中间和末尾都不能有逐条底图。
    paints=[]; darkeners=[]; boxes=[]
    for sel,fields in selectors:
        for name,val,important in fields:
            if name in ("backdrop-filter","box-shadow","text-shadow","filter"):
                check(val=="none",key+" active effect: "+val)
            if name=="background" and "url(" in val:
                paints.append(sel)
            if name=="background" and val=="var(--hj-page)":
                darkeners.append(sel)
            if name=="background" and val=="var(--hj-composer)":
                boxes.append(sel)
    nodes=list(root.iter_subtree())
    def hits(group):
        return [el for el in nodes if any(sel.test(el) for sel in group)]
    backgrounds=hits(paints)
    reading=hits(darkeners)
    inputs=hits(boxes)
    check(len(backgrounds)==1 and "data-app-shell-frame" in backgrounds[0].etree_element.attrib,key+" wallpaper only on frame")
    check(len(reading)==1 and reading[0].id=="feed",key+" one reading background")
    check(len(inputs)==1 and inputs[0].id=="inner",key+" one composer surface")
    articles=[el for el in nodes if "data-octane-turn" in el.etree_element.attrib]
    check(len(articles)==120,"120 messages in isolated sample")
    for el in articles:
        check(not any(sel.test(el) and any(name in ("background","background-color","box-shadow","border-radius","filter","backdrop-filter") for name,val,imp in props) for sel,props in selectors if not sel.pseudo_element),key+" no message decoration")
    check("gradient(" not in src and "blur(" not in src and "saturate(" not in src and "data:image/png" not in src,key+" no extra textures")
    # 非工作区页面没有输入框或消息容器，主图不能落在登录和普通外部页面上。
    for raw in ['<html data-codex-os="win32"><body><main data-app-shell-frame><form></form></main></body></html>',
                '<html><body><main data-app-shell-frame><div data-composer-body></div></main></body></html>']:
        other=ElementWrapper.from_html_root(html.fromstring(raw))
        check(not any(sel.test(node) for sel in paints for node in other.iter_subtree()),key+" scoped to the app only")
    print(key,"120 messages: one image, one flat reading surface, one composer, zero per-message effects")

# 离线预览不允许存在外部资源，并须能切换深浅两套内置样式。
for mode in ("night","day","full-night","full-day"):
    verify(mode)
    check_scroll(mode)
page = html.fromstring((build/"文字与按钮预览.html").read_bytes())
check(not page.xpath("//*[@src or @href or @action]"), "external dependency")
for theme in ("day","night","full-day","full-night"):
    check("--hj-select:" in page.get_element_by_id(theme).text,"missing offline palette")
check(page.get_element_by_id("undo").get("disabled") is not None,"disabled attribute")
print("PASS",count,"static checks")
