"""Keep Rust objects and C objects with EM_JS. Normalize LLVM 20 feature metadata for .NET 10 wasm-opt."""
import pathlib, subprocess, sys, tempfile
source, dest, ar = sys.argv[1:]
def uleb(data,i):
    n=shift=0
    while True:
        b=data[i]; i+=1
        n|=(b&127)<<shift
        if b<128:return n,i
        shift+=7

def compatible(data):
    out=bytearray(data[:8])
    i=8
    while i<len(data):
        size,j=uleb(data,i+1)
        end=j+size
        if data[i]==0 and data[j:end].startswith(b'\x0ftarget_features'):
            count,k=uleb(data,j+16)
            keep=[]
            for _ in range(count):
                n,p=uleb(data,k+1)
                # Old Binaryen includes memory.copy/fill in bulk-memory and accepts padded indirect calls.
                if data[p:p+n] not in (b'bulk-memory-opt',b'call-indirect-overlong'):
                    keep.append(data[k:p+n])
                k=p+n
            payload=data[j:j+16]+bytes([len(keep)])+b''.join(keep)
            n=len(payload)
            out+=bytes([0,(n&127)|128,n>>7])+payload
        else:out+=data[i:end]
        i=end
    return out

def members(data):
    """Name and bytes of each object. Read here, not with "ar x": every crate's src/web.c gives an object of the same
    name, and unpacked into one folder they overwrite each other."""
    assert data[:8]==b'!<arch>\n'
    i,names=8,b''
    while i<len(data):
        name,size=data[i:i+16].decode().rstrip(),int(data[i+48:i+58])
        body=data[i+60:i+60+size]
        i+=60+size+size%2
        if name=='//':names=body
        elif name not in('/','/SYM64/'):
            if name[0]=='/':name=names[int(name[1:]):].split(b'\n',1)[0].decode()
            yield name.rstrip('/'),body

with tempfile.TemporaryDirectory() as root:
    root=pathlib.Path(root)
    files=[]
    for name,body in members(pathlib.Path(source).read_bytes()):
        # C files with EM_JS stay too: they carry the JavaScript the library calls.
        if name.endswith('.rcgu.o') or b'__em_js__dui_' in body:
            files.append(f'{len(files)}.{name}')
            (root/files[-1]).write_bytes(compatible(body))
    assert files
    (root/'files.rsp').write_text('\n'.join(files))
    subprocess.run([ar,'rcs','bridge.a','@files.rsp'],cwd=root,check=True)
    pathlib.Path(dest).write_bytes((root/'bridge.a').read_bytes())
