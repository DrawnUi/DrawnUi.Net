"""Render offline feature browser from Add3d-features.md. No network or dependencies."""
from pathlib import Path
from html import escape
import sys
base = Path(__file__).resolve().parent
source = base / 'Add3d-features.md'
out = Path(sys.argv[1]) if len(sys.argv)>1 else source.with_suffix('.html')
rows = []
groups = []
seen = set()
features = False
for line in source.read_text(encoding='utf-8-sig').splitlines():
    if line.startswith('Reviewed '):
        date = line.split(' ·')[0]
    if line.startswith('## '):
        group = line[3:]
    # Only tables with the feature columns become rows; other tables stay in the .md.
    features = line.startswith('|') and (line.startswith('| Feature |') or features)
    if not features or line.startswith(('| Feature |','|---')):
        continue
    cells = [cell.strip() for cell in line.strip('|').split('|')]
    if len(cells)!=5 or not all(cells) or cells[1] not in ('Core','Local','Alpha','Sample','Open'):
        raise ValueError(line)
    key = group, cells[0]
    if key in seen:
        raise ValueError(key)
    seen.add(key)
    if group not in groups:
        groups.append(group)
    rows.append([group]+cells)
if groups != ['World3D','Model and Scene','Sample effects and open work','Host evidence']:
    raise ValueError(groups)
def render(row):
    group,title,status,rust,net,notes=map(escape,row)
    return f"""<tr data-group="{group}" data-stage="{status}" data-rust="{int(rust!='—')}" data-net="{int(net!='—')}"><td><b>{title}</b><small>{group}</small></td><td><span class="{status}">{status}</span></td><td data-label="Rust">{rust}</td><td data-label="C#">{net}</td><td>{notes}</td></tr>"""
page = r"""<!DOCTYPE html><html lang="en"><meta charset="utf-8"><meta name="viewport" content="width=device-width,initial-scale=1">
<title>DrawnUI · Add3D feature register</title>
<style>
*{box-sizing:border-box}body{margin:0;background:#f4f6fa;color:#162439;font:15px/1.5 system-ui,sans-serif}main{max-width:1480px;margin:auto;padding:30px 4% 60px}header{background:#111b30;color:white;padding:32px 4%;border-radius:18px}header div{color:#7ee2c2;font-weight:700;font-size:12px;letter-spacing:.12em}h1{font-size:clamp(26px,4vw,48px);line-height:1.1;letter-spacing:-.045em;margin:13px 0}p{margin:6px 0;max-width:92ch}header p{color:#c9d6eb}nav,.filters{display:flex;gap:8px;flex-wrap:wrap}nav{margin:23px 0 12px}button,input,select{border:1px solid #cad2df;border-radius:9px;background:white;color:inherit;font:inherit;padding:10px 14px;max-width:100%}button,select{cursor:pointer}button[aria-pressed=true]{color:white;background:#274da7;border-color:#274da7}input{flex:1;min-width:180px}details{margin-top:20px;color:#455873}summary{cursor:pointer;font-weight:600}output{display:block;margin:18px 0 8px;color:#455873;font-variant-numeric:tabular-nums}table{table-layout:fixed;width:100%;border-collapse:collapse;background:white}td,th{padding:14px 13px;vertical-align:top;text-align:left;border-bottom:1px solid #e0e6ef;overflow-wrap:anywhere}th{position:sticky;top:0;background:#e7ebf4;color:#334769;font-size:13px}th:first-child{width:20%}th:nth-child(2){width:10%}th:nth-child(3),th:nth-child(4){width:18%}td:nth-child(3),td:nth-child(4){font:13px/1.6 Consolas,monospace;color:#314a70}small{display:block;color:#677890;margin-top:5px}span{font-weight:700;font-size:12px;padding:4px 8px;border-radius:6px}.Core{background:#ccf3e4;color:#156352}.Alpha{background:#e1ecff;color:#264d9c}.Local{background:#eae0ff;color:#5f36a8}.Open{background:#ffebcb;color:#894b08}.Sample{background:#e1f1f2;color:#215559}tbody tr:hover{background:#f5faff}footer{margin-top:20px;color:#556987;font-size:13px}a{color:#254aa0}
@media(max-width:830px){main{padding:12px}header{padding:22px}nav button{font-size:13px;padding:7px}thead{display:none}table,tbody,tr:not([hidden]),td{display:block}tr{padding:10px 12px;border-bottom:3px solid #e6ebf3}td{padding:5px;border:0}td[data-label]::before{content:attr(data-label);font:bold 12px system-ui;display:inline-block;width:44px}td:first-child{font-size:17px}small{font-size:12px;margin:0}.filters>*{flex:1 1 45%}}
</style><main><header><div>DRAWNUI &nbsp; / &nbsp; ENGINEERING &nbsp; · &nbsp; @DATE</div><h1>Add3D feature register</h1><p>Development snapshot for Rust, .NET and React. Check renderer, host and limitations before promising support. Package availability requires separate verification.</p></header>
<details><summary>How to read status and evidence</summary><p>Core means established source support. Alpha means development code. Local includes changes outside pushed snapshot. Sample means app-owned implementation. Open means missing or awaiting evidence. A dash means no matching entry verified here.</p><p>Host tests cover selected features. Model and Scene use separate rendering paths from World3D. React exposes Model and Scene only in reviewed source. App presets, art, transitions and device budgets remain app responsibilities.</p></details>
<nav aria-label="Scope">@TABS</nav>
<div class="filters"><input type="search" id="search" aria-label="Search features" placeholder="Search features, APIs, evidence…"><select id="stage" aria-label="Status"><option value="">All statuses</option><option>Core</option><option>Alpha</option><option>Local</option><option>Sample</option><option>Open</option></select><select id="platform" aria-label="Implementation"><option value="">All entries</option><option value="net">C# entry</option><option value="rust">Rust entry</option><option value="both">Both entries</option><option value="gap">Rust with no C# entry</option></select><button id="clear">Reset</button></div>
<output aria-live="polite"></output><table><thead><tr><th>Feature</th><th>Status</th><th>Rust</th><th>C# / .NET</th><th>Evidence and limits</th></tr></thead><tbody>@ROWS</tbody></table>
<footer>Lead3D · Source of record <a href="Add3d-features.md">Add3d-features.md</a> · See <a href="Add3d-alpha.md">Alpha audit</a> for host checks and test scope.</footer></main>
<script>
const q=s=>document.querySelector(s),tabs=[...document.querySelectorAll('nav button')],rows=[...document.querySelectorAll('tbody tr')],search=q('#search'),stage=q('#stage'),platform=q('#platform');
let group='';
function update(){
 const words=search.value.toLowerCase().trim().split(/\s+/),p=platform.value;
 let count=0;
 for(const row of rows){
  const d=row.dataset,r=d.rust==='1',n=d.net==='1';
  row.hidden=!!((group&&group!==d.group)||(stage.value&&stage.value!==d.stage)||(p==='gap'&&(!r||n))||(p==='both'&&!(r&&n))||(p==='net'&&!n)||(p==='rust'&&!r)||!words.every(w=>row.textContent.toLowerCase().includes(w)));
  if(!row.hidden)count++;
 }
 tabs.forEach(t=>t.setAttribute('aria-pressed',String(t.dataset.group===group)));
 q('output').textContent=count?count+' of '+rows.length+' entries':'No matching entries. Try removing filters.';
}
tabs.forEach(t=>t.onclick=()=>{group=t.dataset.group;update()});
q('#clear').onclick=()=>{group=search.value=stage.value=platform.value='';update()};
[search,stage,platform].forEach(el=>el.oninput=update);update();
</script></html>"""
tabs=''.join(f'<button data-group="{escape(g)}">{escape(g or "All")} · {sum(not g or r[0]==g for r in rows)}</button>' for g in ['']+groups)
out.write_text(page.replace('@ROWS','\n'.join(map(render,rows))).replace('@TABS',tabs).replace('@DATE',escape(date)),encoding='utf8')
print(f'{len(rows)} entries in {out}')
