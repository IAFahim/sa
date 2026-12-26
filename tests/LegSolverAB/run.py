import argparse, hashlib, json, os, platform, re, shutil, subprocess, sys, tempfile
from pathlib import Path

HERE = Path(__file__).resolve().parent
SDK, RUNTIME = '10.0.403', '10.0.14'
DEFINES = ('TRACE','RELEASE','NET','NET10_0','NETCOREAPP',
           'NET5_0_OR_GREATER','NET6_0_OR_GREATER','NET7_0_OR_GREATER','NET8_0_OR_GREATER',
           'NET9_0_OR_GREATER','NET10_0_OR_GREATER','NETCOREAPP1_0_OR_GREATER','NETCOREAPP1_1_OR_GREATER',
           'NETCOREAPP2_0_OR_GREATER','NETCOREAPP2_1_OR_GREATER','NETCOREAPP2_2_OR_GREATER',
           'NETCOREAPP3_0_OR_GREATER','NETCOREAPP3_1_OR_GREATER')
TREE = '2b810147c2b3e389f2e409cc4e16031eb443936c'
SOURCE = 'cf4f39db585953a1fe0c487ffbb0bfc9f65cad0def7175db7270181ba6458a78'
CASES = {'reference': (), 'control': (), 'tilt-cache': ('Legs/Fulcrum.cs','Legs/LegRig.cs'),
         'tilt-y-up': ('Legs/Fulcrum.cs',), 'five-operators': ('Numerics/Float3.cs','Numerics/Quaternion.cs')}

def run(cmd, **kw):
    p = subprocess.run(cmd, stdout=subprocess.PIPE, stderr=subprocess.STDOUT, text=True, **kw)
    if p.returncode:
        raise RuntimeError(f'{cmd[0]} exited {p.returncode}:\n{p.stdout}')
    return p.stdout.strip()

def lf(path):
    return path.read_bytes().replace(b'\r\n',b'\n')

def operator_direction(patch):
    hint=b'[MethodImpl(MethodImplOptions.AggressiveInlining)]'
    edits=[line[:1] for line in patch.splitlines() if line[:1] in (b'+',b'-') and line[1:].strip()==hint]
    if edits==[b'-']*5:
        return 'reference hinted, candidate unhinted'
    if edits==[b'+']*5:
        return 'reference unhinted, candidate hinted'
    raise ValueError('Expected five operator inlining hints added or removed together.')

def cpu():
    if sys.platform == 'linux':
        m = re.search(r'^model name\s*:\s*(.+)$',Path('/proc/cpuinfo').read_text(),re.M)
        return m[1] if m else platform.machine()
    if sys.platform == 'darwin':
        return run(['sysctl','-n','machdep.cpu.brand_string'])
    if os.name == 'nt':
        return run(['powershell','-NoProfile','-NonInteractive','-Command','(Get-CimInstance Win32_Processor).Name'])
    return platform.processor()

def main():
    parser=argparse.ArgumentParser()
    parser.add_argument('--repo',type=Path,default=HERE.parents[1])
    parser.add_argument('--output',type=Path,default=Path('leg-solver-ab.jsonl'))
    parser.add_argument('--smoke',action='store_true')
    args=parser.parse_args()
    repo=args.repo.resolve()
    def git(*cmd): return run(['git','-C',str(repo),*cmd])
    def record(**row):
        line=json.dumps(row,sort_keys=True)
        with args.output.open('a',encoding='utf-8') as f: print(line,file=f)
        print(line,flush=True)
    args.output.write_text('',encoding='utf-8')
    src=repo/'src/SA.Motion'
    files=sorted((p for p in src.rglob('*.cs') if not {'bin','obj'}.intersection(p.relative_to(src).parts)), key=lambda p:p.relative_to(src).as_posix())
    h=hashlib.sha256()
    for p in files:
        h.update(p.relative_to(src).as_posix().encode()+b'\x00'+hashlib.sha256(lf(p)).digest())
    if git('rev-parse','HEAD:src/SA.Motion')!=TREE or h.hexdigest()!=SOURCE:
        raise ValueError('Core source changed; rebase candidate patches and validate before benchmarking.')
    dotnet=shutil.which('dotnet')
    if not dotnet: raise ValueError('Missing dotnet')
    sdks=run([dotnet,'--list-sdks'])
    sdk=next(Path(line.split('[',1)[1].rstrip(']')) for line in sdks.splitlines() if line.startswith(SDK+' '))
    csc=sdk/SDK/'Roslyn/bincore/csc.dll'
    refs=sorted((sdk.parent/'packs/Microsoft.NETCore.App.Ref'/RUNTIME/'ref/net10.0').glob('*.dll'))
    if not refs: raise ValueError('No pinned runtime reference assemblies')
    patches={name:lf(HERE/'candidates'/(name+'.patch')) for name,edited in CASES.items() if edited}
    record(kind='environment',head=git('rev-parse','HEAD'),tree=TREE,source_digest=SOURCE,cpu=cpu(),
           os=platform.platform(),arch=platform.machine(),runner=os.getenv('RUNNER_NAME','local'),
           image=os.getenv('ImageVersion'),sdk=SDK,runtime=RUNTIME,modules=list(CASES),smoke=args.smoke,
           defines=DEFINES,five_operators=operator_direction(patches['five-operators']))
    with tempfile.TemporaryDirectory() as temp:
        d=Path(temp)
        def build(name,sources,exe=False,links=()):
            opts=['-nologo','-langversion:latest','-optimize+','-deterministic+','-unsafe+','-nullable:enable',
                  '-define:'+';'.join(DEFINES),
                  '-target:'+('exe' if exe else 'library'),'-out:'+str(d/(name+'.dll'))]
            rsp=d/(name+'.rsp')
            rsp.write_text('\n'.join('"'+v+'"' for v in [*opts,*('-r:'+str(p) for p in refs),*links,*map(str,sources)]),encoding='utf-8')
            run([dotnet,str(csc),'@'+str(rsp)])
        build('Probe',[HERE/'Probe.cs'])
        probe='-r:'+str(d/'Probe.dll')
        for name,edited in CASES.items():
            root=d/name
            for rel in edited:
                p=root/'src/SA.Motion'/rel
                p.parent.mkdir(exist_ok=True,parents=True)
                p.write_bytes(lf(src/rel))
            if edited:
                patch=d/(name+'.patch')
                patch.write_bytes(patches[name])
                run(['git','apply','--no-index','--whitespace=error',str(patch)],cwd=root,
                    env={**os.environ,'GIT_CEILING_DIRECTORIES':str(d)})
            build(name,[*(root/'src/SA.Motion'/p.relative_to(src) if p.relative_to(src).as_posix() in edited else p for p in files),HERE/'Population.cs'],links=[probe])
        aliases=['baseline','identical','cache','axis','operators']
        build('Trial',[HERE/'Trial.cs'],True,[probe,*('-reference:'+a+'='+str(d/(n+'.dll')) for a,n in zip(aliases,CASES))])
        (d/'Trial.runtimeconfig.json').write_text(json.dumps({'runtimeOptions':{'tfm':'net10.0','rollForward':'Disable',
                                                    'framework':{'name':'Microsoft.NETCore.App','version':RUNTIME}}}))
        def trial(stage,variant,legs,surface,flip,mode):
            env={**os.environ,'DOTNET_TieredCompilation':'1','DOTNET_TieredPGO':str(mode)}
            out=run([dotnet,str(d/'Trial.dll'),stage,variant,str(legs),str(surface),str(flip)],env=env)
            record(pgo=mode,tiered=1,**json.loads(out))
        variants=list(CASES)[1:]
        modes=[1] if args.smoke else [1,0]
        surfaces=[1] if args.smoke else [0,1,2]
        for mode in modes:
            for v in variants:
                for legs in ([2] if args.smoke else [2,4]):
                    for s in surfaces: trial('audit',v,legs,s,0,mode)
        for mode in modes:
            for s in surfaces:
                for v in variants:
                    for flip in ([0] if args.smoke else [0,1]): trial('time',v,2,s,flip,mode)
        record(kind='complete',status='parity-passed; timing informational')

if __name__=='__main__': main()
