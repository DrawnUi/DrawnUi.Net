"""Compares the types of every dui_* call between the C# declarations and the Rust exports.

python dev/check-native-calls.py <DrawnUi.Rust folder>. Exit code 1 when a call differs, such as a C# int against a
Rust usize: it reads stray upper bits and fails at random.
"""
import glob, os, re, sys

R = sys.argv[1].replace('\\', '/').rstrip('/') + '/'
N = os.path.dirname(os.path.dirname(os.path.abspath(__file__))).replace('\\', '/') + '/src/'
rust={}
for f in glob.glob(R+'**/src/**/*.rs',recursive=True)+glob.glob(R+'dev/**/*.rs',recursive=True):
    if '/target' in f.replace('\\','/'): continue
    s=open(f,encoding='utf-8',errors='replace').read()
    s=re.sub(r'#\[cfg\(target_os="android"\)\]\s*\w+\s*:[^,\)]*,','',s)  # Vulkan's extra arguments of dui_world_frame_v1
    for m in re.finditer(r'extern "C" fn (\w+)\s*\((.*?)\)\s*(?:->\s*([^{]+?))?\s*\{',s,re.S):
        ps=[re.sub(r'\s+',' ',p).strip() for p in re.split(r',(?![^\[\(]*[\]\)])',m[2]) if p.strip()]
        rust.setdefault(m[1],[]).append((f.replace('\\','/')[len(R):],[p.split(':',1)[1].strip() for p in ps if ':' in p],(m[3] or '').strip()))
def rk(t):
    if '*' in t or 'fn(' in t or 'Option<' in t: return 'ptr'
    return {'usize':'word','isize':'word','u64':'8','i64':'8','u32':'4','i32':'4','f32':'f4','f64':'f8','u8':'1','bool':'1','c_int':'4','Transcode':'ptr','':'void'}.get(t.split('::')[-1],t)
def ck(t):
    t=re.sub(r'\[.*?\]','',t).strip(); t=re.sub(r'^(ref|out|in)\s+.*','PTR',t)
    if t=='PTR' or '*' in t or t.endswith('[]') or t in('string','byte[]'): return 'ptr'
    return {'int':'4','uint':'4','ulong':'8','long':'8','nint':'word','nuint':'word','IntPtr':'word','UIntPtr':'word','float':'f4','double':'f8','byte':'1','bool':'BOOL','void':'void'}.get(t,t)
n=bad=0
for f in glob.glob(N+'**/*.cs',recursive=True):
    if '\\obj\\' in f or '\\bin\\' in f: continue
    s=open(f,encoding='utf-8',errors='replace').read()
    for m in re.finditer(r'static\s+(?:unsafe\s+)?(?:extern|partial)\s+(?:unsafe\s+)?([\w\*\[\]]+)\s+(\w+)\s*\(([^;{]*?)\)\s*;',s,re.S):
        if m[2] not in rust: continue
        n+=1
        cs=[re.sub(r'\s+',' ',p).strip() for p in m[3].split(',') if p.strip()]
        ct=[ck(re.sub(r'\s*=.*','',p).rsplit(' ',1)[0]) if not re.match(r'^(ref|out|in) ',re.sub(r'\[.*?\]','',p).strip()) else 'ptr' for p in cs]
        ok=False; best=None
        for (rf,rp,rr) in rust[m[2]]:
            rt=[rk(t) for t in rp]
            same=len(rt)==len(ct) and all(a==b or {a,b}=={'ptr','word'} for a,b in zip(rt,ct)) and (rk(rr)==ck(m[1]) or {rk(rr),ck(m[1])}=={'ptr','word'})
            ok|=same; best=(rf,rp,rr)
        if not ok:
            bad+=1
            print(m[2],'\n   C#  ',m[1],cs,'\n   Rust',best[2],best[1],best[0])
print(n,'calls compared,',bad,'differ')
sys.exit(1 if bad else 0)
