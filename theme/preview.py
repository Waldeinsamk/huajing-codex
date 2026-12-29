"""把离线回归页和正式程序生成的极简明暗 CSS 合并为可双击打开的本地预览。"""
from pathlib import Path

# 只读取可复现的固定样例。样式均由 Verify.ps1 在构建目录生成。
base = Path(__file__).resolve().parent
build = base.parent / "build"
page = (base / "fixture.html").read_text(encoding="utf-8")
themes = {key: (build / (key+".css")).read_text(encoding="utf-8-sig") for key in ("night","day","full-night","full-day")}

# 已调色的底图与全幅透明衬底分开内嵌，每次只显示选中的一张。
styles=""
for key,css in themes.items():
    if css.count("data:image/jpeg;base64,")!=1 or "data:image/png" in css or "blur(" in css:
        raise RuntimeError("每个主题只允许一张壁纸且不能模糊")
    styles += '<style id="'+key+'" media="'+("all" if key=="night" else "not all")+'">'
    styles += css + '</style>\n'

# 限制该预览页只能读取内嵌资源。按钮只切换固定内容，没有提交或读取用户输入的逻辑。
tag = '<link rel="stylesheet" href="night.css" id="art">'
if page.count(tag) != 1:
    raise RuntimeError("找不到固定预览样式挂载点")
page = page.replace(tag, styles)
page = page.replace('<meta charset="utf-8">','''<meta charset="utf-8">
<meta http-equiv="Content-Security-Policy" content="default-src 'none'; style-src 'unsafe-inline'; script-src 'unsafe-inline'; img-src data:; form-action 'none'; base-uri 'none'">''')
if "component('theme').onclick" not in page or 'href="night.css"' in page or '@@' in page:
    raise RuntimeError("样式切换逻辑无效")
target=build/"文字与按钮预览.html"
target.write_text(page,encoding="utf-8")
print(target.name, target.stat().st_size)
