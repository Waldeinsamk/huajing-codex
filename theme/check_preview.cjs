// 离线测试预览页的状态切换。使用内存中的固定节点替身，无浏览器、真实页面、网络或窗口访问。
const fs = require("node:fs");
const path = require("node:path");
const vm = require("node:vm");
const assert = require("node:assert/strict");
const html = fs.readFileSync(path.join(__dirname,"../build/文字与按钮预览.html"),"utf8");
const script = html.match(/<script>([\s\S]+?)<\/script>/)[1];
assert.doesNotMatch(script,/fetch\(|XMLHttpRequest|WebSocket|sendBeacon|localStorage|sessionStorage|document\.cookie/);
assert.doesNotMatch(html,/<(?:link|iframe|object|video|img|audio)\b/i);
assert.equal((html.match(/data:image\/jpeg;base64,/g)||[]).length,4);
assert.equal((html.match(/data:image\/png;base64,/g)||[]).length,0);

// 只实现样例所依赖的文本、属性和按钮状态，不用于模拟真实布局或测量帧率。
class Item {
  constructor(type){this.type=type; this.children=[]; this.props=new Map(); this.hidden=false;}
  setAttribute(k,v){this.props.set(k,v);}
  toggleAttribute(k,v){if(v)this.props.set(k,"");else this.props.delete(k);}
  append(...nodes){for(const node of nodes) {
    if(node.type==="fragment")this.children.push(...node.children);
    else this.children.push(node);
  }}
  replaceChildren(){this.children=[];}
  querySelector(sel){assert.equal(sel,"form");return form;}
  click(){this.onclick();}
}
const form=new Item("form");
const nodes=new Map();
for(const match of html.matchAll(/<([a-z0-9]+)\b[^>]*?\bid="([\w-]+)"[^>]*>/gi)){
  const element=new Item(match[1]);
  element.hidden=/\bhidden\b/.test(match[0]);
  element.media=(match[0].match(/media="([^"]+)"/)||[])[1];
  assert.ok(!nodes.has(match[2]),"unique ID "+match[2]);
  nodes.set(match[2],element);
}
const get=id=>nodes.get(id);
const document={createElement:t=>new Item(t),createDocumentFragment:()=>new Item("fragment"),getElementById:get};
vm.runInNewContext(script,{document},{timeout:3000});

// 多轮切换明暗不重建消息，且同一时刻只能有一个背景。
const modes=["night","day","full-night","full-day"];
const current=()=>modes.filter(key=>get(key).media==="all");
assert.equal(get("feed").children.length,120);
const content=get("feed").children[58];
for(let n=0;n<6;n++){
  for(const [key,expected] of [["scope","full-night"],["theme","full-day"],["scope","day"],["theme","night"]]){
    get(key).click();
    assert.deepEqual(current(),[expected]);
    assert.equal(get("feed").children[58],content);
  }
}
for(const [tab,page] of [["home","welcome"],["editor","code"],["reader","read"],["colors","contrast"]]){
  get(tab).click();assert.equal(get(page).hidden,false);
  assert.equal(get("feed").children.length,0);
}
get("view").click();assert.equal(get("example").hidden,false);
get("wholeCard").click();assert.equal(get("example").hidden,true);
get("long").click();
assert.equal(get("feed").children.length,120);
console.log("PASS offline preview: 4 modes, 120 items, 24 switches, 5 tabs and review toggle.");
