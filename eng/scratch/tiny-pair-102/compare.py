#!/usr/bin/env python3
"""Exact six-arm managed-only SA102 differential. No native, package, or timing claim."""
import base64,hashlib,json,os,pathlib,re,resource,shlex,signal,stat,subprocess as sp,sys,time,xml.etree.ElementTree as ET,zipfile
from collections import Counter
P=pathlib.Path
BASE='4b22df37a046ca8abecf12788a52d30bfc6bb1c4'
BASE_TREE='35b8dddc942151fb930fa444721559f9bc888d2f'
MANIFEST_SHA='a558efca0f9bc1aaedff98489f19a9df14e5ed5d8cdb427c22d561e52c6babc9'
CASES_SHA='f7e7e9f3cbcdbcba62f85f3982f39151c45a1b395010bc9ee3dae6747f33c948'
SDKVER='10.0.405'; RUNTIME='10.0.16'
SDK_ANALYZER_TARGET_SHA='d5442ad54dbc954440fb344eceb5ae8b3c61cf76971c1b6943e14befcd00098e'
SDK_ANALYZER_NAMES=('Microsoft.CodeAnalysis.CSharp.NetAnalyzers.dll','Microsoft.CodeAnalysis.NetAnalyzers.dll')
ROLES=('e497','e648','c4cf')
TFMS=('net10.0','netstandard2.1')
TREES={'e497':'fe196ea63863c2091a056474ecb66a5d095710ef','e648':'236558dcd780ea38b3434240a79962e527e934db','c4cf':'043ecb8ae79e193584c747437b112eff7b86bf34'}
FILTER='FullyQualifiedName~SA.Animation.Tests.MotionWarpSmallCapTests|FullyQualifiedName~SA.Animation.Tests.TinyWideMotionWarpCompositionTests|FullyQualifiedName~SA.Animation.Tests.TinyFiniteMotionWarpExactCapEqualityTests'
LIBS=('SA.Motion','SA.Animation','SA.Shape','SA.Animation.Content')
TEST='SA.Animation.Tests'
MODULES=LIBS+(TEST,)
DIRECT={'SA.Motion':(), 'SA.Animation':('SA.Motion',), 'SA.Shape':('SA.Animation',), 'SA.Animation.Content':('SA.Animation','SA.Shape'), TEST:('SA.Animation','SA.Animation.Content')}
TRANS={'SA.Motion':(), 'SA.Animation':('SA.Motion',), 'SA.Shape':('SA.Animation','SA.Motion'), 'SA.Animation.Content':('SA.Animation','SA.Motion','SA.Shape'), TEST:LIBS}
VER={'SA.Motion':'0.1.0','SA.Animation':'0.1.1','SA.Shape':'0.1.0','SA.Animation.Content':'0.1.0'}
MEM=5480000
DISK=8*1024**3
CAP=2*1024**3
LOG_MAX=32*1024**2
TRACE_MAX=16*1024**2
MAX_GAP=2.0
INTERVAL=.35
END={'Z','X'}
ARCHIVE_PINS={"microsoft.codecoverage.18.0.0.nupkg":"d5137185e09801232eb030b8f015ed68edcc867227c35e4955f8df2ccd553060","microsoft.net.test.sdk.18.0.0.nupkg":"f625bef66bcc7998035f04a8474f1b9ef44db0de234fc39559c8eade5704f9cb","microsoft.testplatform.objectmodel.18.0.0.nupkg":"3bf8af1dda083beab59f46f227d3993b8aae3aa002383dcadd09b4d307e1b999","microsoft.testplatform.testhost.18.0.0.nupkg":"a80217d91ab1ae7875c5a6118c26e492fbcc9b8d3ba322a286ac958d4457e706","netstandard.library.ref.2.1.0.nupkg":"46ea2fcbd10a817685b85af7ce0c397d12944bdc81209e272de1e05efd33c78a","newtonsoft.json.13.0.3.nupkg":"872fc189e638ab1056555b03aaa38f68bcb54286e221aa646eb1129babf63c77","xunit.2.9.3.nupkg":"04fae949b8e5201ecfa07fa8702baca8c0eb3198114194b3793789cc72bf23d7","xunit.abstractions.2.0.3.nupkg":"d03d72fc2df8880448f7a81bddb00e1bcb5c18f323c7e7cc69b4cfa727469403","xunit.analyzers.1.18.0.nupkg":"0ce81a98b9df8bd51ae480e6dc9566f4c68e15b4926e6ab997c8f634f3b7a9dd","xunit.assert.2.9.3.nupkg":"bc760e75ef1b775d293a6afb89301836d3e5a87cec265e31dedd430ee61d0c20","xunit.core.2.9.3.nupkg":"aa4550f09c3f2d95a6c62ae43cec22af2edbbd99f722e691ceefeca761fc6a7c","xunit.extensibility.core.2.9.3.nupkg":"99ca555fe9b447b1747aff426819db6a2f60b6ee0655caa28c4b91a9ef3d0f48","xunit.extensibility.execution.2.9.3.nupkg":"dabc4cb360ede1c01c98e14cc0fe587774693f40679a22fc71794acac5d8d23c","xunit.runner.visualstudio.3.1.5.nupkg":"3b9eb9efcf3840695db33b045901420d14d7562141999e06182fb8894faeb124"}

def check(ok,msg):
    if not ok:raise RuntimeError(str(msg))
def sha(b):return hashlib.sha256(b).hexdigest()
def digest(p):
    p=P(p);check(p.is_file() and not p.is_symlink() and p.resolve()==p,('canonical regular file',str(p)))
    with p.open('rb') as f:return hashlib.file_digest(f,'sha256').hexdigest()
def raw(p,h=None):
    p=P(p);check(p.is_file() and not p.is_symlink() and p.resolve()==p,('canonical input',str(p)))
    b=p.read_bytes();check(h is None or sha(b)==h,('input seal',p.name));return b
def doc(p,h=None):return json.loads(raw(p,h))
def jhash(x):return sha(json.dumps(x,sort_keys=True).encode())
def write(p,x):
    with P(p).open('x',encoding='utf8') as f:
        json.dump(x,f,sort_keys=True,indent=2);f.write('\n');f.flush();os.fsync(f.fileno())
def exclusive(p,b,mode=0o644):
    fd=os.open(p,os.O_WRONLY|os.O_CREAT|os.O_EXCL|os.O_NOFOLLOW,mode)
    with os.fdopen(fd,'wb') as f:f.write(b);f.flush();os.fsync(f.fileno())
def absent(p):return not p.exists() and not p.is_symlink()
def folder(p):
    p.mkdir(mode=0o700);check(p.resolve()==p and p.stat().st_uid==os.getuid(),'fresh private directory');return p
def safe_rel(s):
    p=P(s);check(not p.is_absolute() and p.as_posix()==s and all(x not in ('.','..','') for x in p.parts),'relative source path');return p
def blob(b):return hashlib.sha1(b'blob '+str(len(b)).encode()+b'\0'+b).hexdigest()
def md(p):return '100'+oct(stat.S_IMODE(p.stat().st_mode)&0o777)[2:].zfill(3)
def normalized(x,source):
    if isinstance(x,str):return re.sub(re.escape(str(source))+r'(?=$|[/\\=,;])','<source>',x)
    if isinstance(x,list):return [normalized(v,source) for v in x]
    if isinstance(x,dict):
        out={normalized(k,source):normalized(v,source) for k,v in x.items()}
        check(len(out)==len(x),'normalization collision');return out
    return x
def git(cwd,*args,binary=False):
    env={'PATH':'/usr/bin:/bin','HOME':str(home),'LANG':'C.UTF-8','LC_ALL':'C.UTF-8','GIT_CONFIG_NOSYSTEM':'1','GIT_CONFIG_GLOBAL':'/dev/null','GIT_TERMINAL_PROMPT':'0','GIT_OPTIONAL_LOCKS':'0'}
    b=sp.check_output(['/usr/bin/git','-c','core.autocrlf=false','-c','core.hooksPath=/dev/null','-c','protocol.file.allow=never',*map(str,args)],cwd=cwd,env=env,timeout=120,stderr=sp.PIPE)
    return b if binary else b.decode().strip()
def index(cwd):
    out={}
    for row in git(cwd,'ls-files','-s','-z',binary=True).split(b'\0'):
        if not row:continue
        a,b=row.split(b'\t',1);mode,obj,stage=a.decode().split();name=b.decode()
        check(stage=='0' and name not in out,'index stage');safe_rel(name);out[name]=(mode,obj)
    return out
def exact_source(cwd,role):
    check(git(cwd,'rev-parse','HEAD')==BASE and git(cwd,'write-tree')==TREES[role],'full projected tree')
    check(not git(cwd,'diff','--name-only') and not git(cwd,'ls-files','--others','--exclude-standard'),'source worktree drift')
    table=index(cwd);check(len(table)==2076,'full source census')
    changes={k for k,v in table.items() if base_index.get(k)!=v}
    check(changes==set(common_rows)|{canonical} and not (set(base_index)-set(table)),'only canonical evaluator plus three common tests')
    selected={**selected_base,**common_rows,canonical:variants[role]}
    for n,(mode,gid,size,h) in selected.items():
        p=cwd/safe_rel(n);b=raw(p);check(table[n]==(mode,gid) and md(p)==mode and len(b)==size and blob(b)==gid and (h is None or sha(b)==h),('selected exact bytes',n))
    check(table[manifest['canonical']['unchangedMirror']][1]==manifest['canonical']['unchangedMirrorGit'] and table[manifest['canonical']['unchangedArtifact']][1]==manifest['canonical']['unchangedArtifactGit'],'managed-only native mirror boundary')
    return jhash({n:[m,g,l,h or digest(cwd/n)] for n,(m,g,l,h) in selected.items()})
def load_inputs():
    global manifest,canonical,selected_base,common_rows,variants,payloads,base_index
    manifest=doc(helper/'manifest.json',MANIFEST_SHA)
    check(manifest['base']['commit']==BASE and manifest['base']['tree']==BASE_TREE and manifest['base']['leaves']==2073 and manifest['common']['rows']==115,'manifest basis')
    check({v['id']:v['full'] for v in manifest['variants']}==TREES and manifest['common']['fullTree']=='376f889b6fcf1df879b46f2655150bebe773c25b','manifest projections')
    check(manifest['oracle']['sha256']==CASES_SHA and manifest['oracle']['rows']==115,'manifest case oracle')
    raw(helper/'cases.json',CASES_SHA)
    canonical=manifest['canonical']['path'];check(canonical=='src/SA.Animation/Gameplay/MotionWarp.cs','canonical path')
    selected_base={n:(m,g,l,None) for n,m,g,l in manifest['selectedBaseRows']};check(len(selected_base)==142,'selected base census')
    common_rows={};variants={};payloads={}
    for r in manifest['common']['fixtures']+[v['payload'] for v in manifest['variants']]:
        name=r['helperFile'];dest=r['destination'];b=raw(helper/safe_rel(name),r['sha256'])
        check(len(b)==r['bytes'] and blob(b)==r['git'] and r['mode']=='100644' and name.endswith('.cs.txt'),'exact source payload')
        payloads[name]=b
        row=(r['mode'],r['git'],r['bytes'],r['sha256'])
        if dest!=canonical:
            check(dest not in common_rows and dest not in selected_base,'fixture collision');common_rows[dest]=row
        else:
            role=next(v['id'] for v in manifest['variants'] if v['payload']==r);variants[role]=row
    check(len(common_rows)==3 and set(variants)==set(ROLES) and len(payloads)==6,'payload census')
    check(git(root,'rev-parse','HEAD')==os.environ.get('GITHUB_SHA') and git(root,'show','-s','--format=%P','HEAD')==BASE and git(root,'rev-parse',BASE+'^{tree}')==BASE_TREE and not git(root,'status','--porcelain','--untracked-files=all'),'exact fresh helper checkout')
    rows=git(root,'ls-tree','-r','-z',BASE,binary=True).split(b'\0');base_index={}
    for row in rows:
        if not row:continue
        a,b=row.split(b'\t',1);m,t,g=a.decode().split();n=b.decode();check(t=='blob' and n not in base_index,'base leaf');safe_rel(n);base_index[n]=(m,g)
    check(len(base_index)==2073 and all(base_index[n]==v[:2] for n,v in selected_base.items()),'exact selected base')
    check(sum(v[2] for v in selected_base.values())==manifest['base']['selectedBytes'],'base bytes')
    check(set(git(root,'diff-tree','--no-commit-id','--name-only','-r','HEAD').splitlines())=={'.github/workflows/'+'ci-102-matched-receipts-4b22.yml'}|{str((helper/n).relative_to(root)) for n in ('compare.py','judge.py','manifest.json','cases.json',*payloads)},'helper-only commit leaves')
    check(all(not (helper/n).is_symlink() and (helper/n).is_file() for n in ('compare.py','judge.py','manifest.json','cases.json',*payloads)),'helper files')
    raw(helper/'judge.py','4c6b217ff941f536669a53bd17c4909f77fc0c7fab7c7d3a3e6ef178ca3d925f')
    return {n:digest(helper/n) for n in ('compare.py','judge.py','manifest.json','cases.json',*payloads)}
def make_arm(role,tfm):
    archive=work/'build'/role/tfm;archive.parent.mkdir(exist_ok=True)
    dst=work/'compile'
    check(absent(dst) and absent(archive),'fresh fixed compile root and distinct archive')
    resources()
    git(root,'worktree','add','--detach',dst,BASE)
    check(git(dst,'rev-parse','HEAD')==BASE and git(dst,'write-tree')==BASE_TREE and index(dst)==base_index and not git(dst,'status','--porcelain','--untracked-files=all'),'fresh base tree')
    for n,(m,g,l,h) in selected_base.items():
        b=raw(dst/n);check(blob(b)==g and len(b)==l and md(dst/n)==m,'exact baseline source '+n)
    for r in manifest['common']['fixtures']:
        dest=dst/r['destination'];check(absent(dest),'new fixture');exclusive(dest,payloads[r['helperFile']])
    r=next(v['payload'] for v in manifest['variants'] if v['id']==role);dest=dst/canonical
    check(blob(raw(dest))==manifest['canonical']['baseGit'],'base evaluator')
    replacement=dest.with_name(dest.name+'.sa102-new')
    exclusive(replacement,payloads[r['helperFile']]);os.replace(replacement,dest)
    git(dst,'add','--',*common_rows,canonical)
    return dst,exact_source(dst,role)
def process_info(pid):
    try:s=(P('/proc')/str(pid)/'stat').read_text()
    except (FileNotFoundError,ProcessLookupError):return None
    i=s.rfind(')');j=s.index('(');a=s[i+2:].split();check(i>j and len(a)>19,'proc stat')
    return a[0],int(a[1]),int(a[2]),int(a[3]),int(a[19])
def owned(i,pid,start):
    return i is not None and start is not None and pid>1 and pid not in (os.getpgrp(),os.getsid(0)) and i[1]==os.getpid() and i[2]==i[3]==pid and i[4]==start
def live_session(pid,known):
    group=[];other=[]
    for p in P('/proc').iterdir():
        if not p.name.isdecimal():continue
        n=int(p.name);i=process_info(n)
        if i is None or i[0] in END or i[3]!=pid:continue
        if i[2]!=pid:other.append(n);continue
        check(known.get(n,i[4])==i[4],'owned process reused');known[n]=i[4];group.append(n)
    return sorted(group),sorted(other)
def ipc_allowed(p,st,pid,known):
    if p.parent!=tmp or pid is None:return False
    match=re.fullmatch(r'dotnet-diagnostic-(\d+)-(\d+)-socket',p.name) if stat.S_ISSOCK(st.st_mode) else re.fullmatch(r'clr-debug-pipe-(\d+)-(\d+)-(?:in|out)',p.name) if stat.S_ISFIFO(st.st_mode) else None
    if not match:return False
    n,start=map(int,match.groups());i=process_info(n)
    if i is not None and i[0] not in END:
        if i[2]!=pid or i[3]!=pid or i[4]!=start or known.get(n,start)!=start:return False
        known[n]=start
    return known.get(n)==start
def stage_size(pid=None,known=None):
    known={} if known is None else known
    size=0;uid=os.getuid();dev=work.stat().st_dev
    for rootdir in (work,out):
        def onerror(e):
            if not isinstance(e,FileNotFoundError):raise e
        for d,dirs,files in os.walk(rootdir,followlinks=False,onerror=onerror):
            for name in dirs+files:
                p=P(d)/name
                try:st=p.lstat()
                except FileNotFoundError:continue
                check(st.st_dev==dev and st.st_uid==uid,'foreign stage entry')
                if stat.S_ISLNK(st.st_mode):
                    check(p.is_relative_to(work),'stage link outside private source')
                    rel=p.relative_to(work).parts
                    if rel==('compile','.agents','skills','sa-unity-cli'):link_root=work/'compile'
                    elif len(rel)==6 and rel[0]=='build' and rel[1] in ROLES and rel[2] in TFMS and rel[3:]==('.agents','skills','sa-unity-cli'):link_root=work/'build'/rel[1]/rel[2]
                    else:raise RuntimeError('unexpected stage link')
                    check(os.readlink(p)=='../../.claude/skills/sa-unity-cli' and p.resolve()==link_root/'.claude/skills/sa-unity-cli','exact tracked source link')
                elif not (stat.S_ISREG(st.st_mode) or stat.S_ISDIR(st.st_mode) or ipc_allowed(p,st,pid,known)):
                    try:p.lstat()
                    except FileNotFoundError:continue
                    raise RuntimeError('unowned or residual stage special file')
                size+=st.st_blocks*512
    return size
def cgroup_headroom():
    entries=[s[3:] for s in P('/proc/self/cgroup').read_text().splitlines() if s.startswith('0::')]
    check(len(entries)==1,'hosted cgroup v2 ownership')
    path=P('/sys/fs/cgroup')/entries[0].lstrip('/')
    check(path.resolve()==path and path.is_dir() and path.is_relative_to(P('/sys/fs/cgroup')),'actual cgroup path')
    current=path;values=[]
    while current.is_relative_to(P('/sys/fs/cgroup')):
        limit=current/'memory.max';usage=current/'memory.current'
        if limit.is_file() or usage.is_file():
            check(limit.is_file() and usage.is_file(),'cgroup memory pair')
            ceiling=limit.read_text().strip();used=int(usage.read_text())
            if ceiling!='max':values.append(int(ceiling)-used)
        if current==P('/sys/fs/cgroup'):break
        current=current.parent
    return min(values)//1024 if values else None
def no_foreign_private_process(pid):
    for d in P('/proc').iterdir():
        if not d.name.isdecimal():continue
        n=int(d.name)
        if n==os.getpid():continue
        i=process_info(n)
        if i is None or i[0] in END or (pid is not None and i[2]==i[3]==pid):continue
        for name in ('exe','cwd'):
            try:p=P(os.readlink(d/name))
            except (FileNotFoundError,ProcessLookupError,PermissionError):continue
            check(not (p.is_absolute() and (p.is_relative_to(work) or p.is_relative_to(sdk))),'unowned process in private comparison stage')
def resources(pid=None,known=None):
    mem=re.search(r'^MemAvailable:\s+(\d+) kB$',P('/proc/meminfo').read_text(),re.M)
    check(mem is not None,'memory availability')
    v=os.statvfs(temp);available=v.f_bavail*v.f_frsize
    n=stage_size(pid,known);headroom=cgroup_headroom();no_foreign_private_process(pid)
    check(sorted(os.sched_getaffinity(0))==affinity and all(p.is_dir() and p.resolve()==p and (p.stat().st_dev,p.stat().st_ino,p.stat().st_uid)==v for p,v in stage_id.items()),'stable machine and private stage identity')
    check(int(mem[1])>=MEM and (headroom is None or headroom>=MEM) and 0<=n<=CAP and available>=DISK,'resource floor or private-stage cap')
    return {'memoryKiB':int(mem[1]),'cgroupHeadroomKiB':headroom,'freeBytes':available,'stageBytes':n}
def finish_session(p,start,known,before_reap=None):
    for k in range(2):
        a=process_info(p.pid);check(owned(a,p.pid,start),'unproven held child')
        group,other=live_session(p.pid,known)
        b=process_info(p.pid);check(owned(b,p.pid,start),'leader changed during census')
        if a[0] not in END or b[0] not in END or group or other:return False
        if k==0 and before_reap is not None:before_reap()
    p.wait(timeout=1);return True
def stop_owned(p,start,known):
    if p is None:return True
    for sig in (signal.SIGTERM,signal.SIGKILL):
        if not owned(process_info(p.pid),p.pid,start):return False
        if finish_session(p,start,known):return True
        group,other=live_session(p.pid,known)
        if not group and other:return False
        check(owned(process_info(p.pid),p.pid,start),'identity before signal')
        try:os.killpg(p.pid,sig)
        except ProcessLookupError:pass
        until=time.monotonic()+5
        while time.monotonic()<until:
            if not owned(process_info(p.pid),p.pid,start):return False
            if finish_session(p,start,known):return True
            group,other=live_session(p.pid,known)
            if not group and other:return False
            time.sleep(.1)
    return finish_session(p,start,known)
def limits():resource.setrlimit(resource.RLIMIT_CORE,(0,0))
def run(name,args,cwd,deadline=300,trace=None,expected=(0,),active_required=True):
    check(signal.getsignal(signal.SIGCHLD)==signal.SIG_DFL,'unreaped child disposition')
    check(re.fullmatch(r'[a-zA-Z0-9.-]+',name) and cwd.is_dir() and cwd.resolve()==cwd,'ordinary command identity')
    loc=rawdir/name;folder(loc);log=loc/('test.log' if trace else 'stdout.log')
    e=dict(env)
    if trace:
        check(trace.parent==loc and absent(trace),'fresh trace')
        e.update(DOTNET_HOST_TRACE='1',DOTNET_HOST_TRACEFILE=str(trace),DOTNET_HOST_TRACE_VERBOSITY='4')
    begin=time.monotonic();until=min(global_deadline,begin+deadline)
    old={s:signal.getsignal(s) for s in (signal.SIGINT,signal.SIGTERM)};pending=[]
    def defer(n,_):
        if not pending:pending.append(n)
    for s in old:signal.signal(s,defer)
    p=None;start=None;known={};reaped=False;identity=None;metrics=[];active=0;gap=0.;last=begin;status='HOLD'
    def sample():
        nonlocal last,gap
        check(owned(process_info(p.pid),p.pid,start),'leader before sample')
        v=resources(p.pid,known);now=time.monotonic();gap=max(gap,now-last);last=now
        check(owned(process_info(p.pid),p.pid,start),'leader after sample')
        check(gap<=MAX_GAP and now<until and not pending,'resource sampling gap/deadline/interruption')
        check(log.stat().st_size<=LOG_MAX and (not trace or absent(trace) or trace.stat().st_size<=TRACE_MAX),'bounded command evidence')
        metrics.append(v)
    try:
        admission=resources();check(not pending and time.monotonic()<until,'pre-admission')
        with log.open('xb') as f:
            last=time.monotonic()
            p=sp.Popen([str(x) for x in args],cwd=cwd,env=e,stdin=sp.DEVNULL,stdout=f,stderr=sp.STDOUT,start_new_session=True,preexec_fn=limits)
            i=process_info(p.pid);check(i is not None,'actual child');start=i[4];check(owned(i,p.pid,start),'direct held session')
            identity={'pid':p.pid,'startTicks':start,'ppid':os.getpid(),'pgid':p.pid,'sid':p.pid}
            write(loc/'started.json',{'identity':identity,'admission':admission})
            while True:
                check(owned(process_info(p.pid),p.pid,start),'actual held leader')
                group,other=live_session(p.pid,known);check(not other,'foreign subgroup in held session')
                sample()
                after,other=live_session(p.pid,known);check(not other,'foreign subgroup after sample')
                active+=bool(set(group)&set(after))
                if finish_session(p,start,known,sample):
                    reaped=True;break
                time.sleep(INTERVAL)
        final=resources();now=time.monotonic();gap=max(gap,now-last)
        check(gap<=MAX_GAP and not pending and now<until and len(metrics)>=2 and (active>0 or not active_required) and p.returncode in expected,'complete expected process and final resource sample')
        status='OK';row={'status':status,'identity':identity,'exit':p.returncode,'terminal':True,'emptySessionScans':2,'samples':len(metrics),'activeSamples':active,'maxSampleGap':gap,'minMemoryKiB':min(x['memoryKiB'] for x in metrics),'minCgroupHeadroomKiB':min((x['cgroupHeadroomKiB'] for x in metrics if x['cgroupHeadroomKiB'] is not None),default=None),'minFreeBytes':min(x['freeBytes'] for x in metrics),'peakStageBytes':max(x['stageBytes'] for x in metrics),'final':final,'stdoutSHA256':digest(log)}
        if trace:row['hosttraceSHA256']=digest(trace)
        write(loc/'terminal.json',row)
        return row,log
    except BaseException:
        if p is not None and not reaped:
            try:reaped=stop_owned(p,start,known)
            except BaseException:reaped=False
        try:write(loc/'HOLD.json',{'status':'HOLD','identity':identity,'leaderReaped':reaped,'noRetry':True,'signal':pending})
        except BaseException:pass
        raise
    finally:
        if p is not None and not reaped:
            try:write(out/'unresolved-HOLD.json',{'status':'HOLD','identity':identity,'retainSession':True,'noRetry':True})
            except BaseException:pass
            try:print('SA102_HOLD_UNRESOLVED_OWNED_SESSION',flush=True)
            finally:os._exit(79)
        for s,v in old.items():signal.signal(s,v)

"""Identity-only evidence comparator for the ordinary NS2.1 compiler closure."""
import hashlib,struct,uuid,pathlib
def must(ok,msg):
    if not ok:raise RuntimeError(str(msg))
def uint(b,p,w):
    must(w in (1,2,4,8) and 0<=p<=len(b)-w,"bounded metadata integer")
    return int.from_bytes(b[p:p+w],"little")
def bounds(b,p,n):
    must(n>=0 and 0<=p<=len(b)-n,"bounded metadata range")
    return b[p:p+n]
def streams(b,p,limit):
    must(bounds(b,p,4)==b"BSJB" and limit<=len(b),"CLI metadata")
    q=p+16+uint(b,p+12,4);count=uint(b,q+2,2);q+=4
    must(1<=count<=16,"stream count")
    out={}
    for _ in range(count):
        o,n=uint(b,q,4),uint(b,q+4,4)
        z=b.index(0,q+8,min(q+40,limit))
        key=b[q+8:z].decode("ascii");q=(z+4)&~3
        must(key not in out and p<=p+o<=limit-n,"stream bounds")
        out[key]=(p+o,n)
    for k,(o,n) in out.items():
        must(o>=q and all(o+n<=v or v+m<=o for j,(v,m) in out.items() if j!=k),"stream overlap")
    return out
def tables(b,o,n):
    must(n>=24,"table header")
    heaps=uint(b,o+6,1);valid=uint(b,o+8,8);p=o+24
    rows={}
    for t in range(64):
        if valid>>t&1:
            rows[t]=uint(b,p,4);p+=4
    must(p<=o+n,"table row counts")
    return heaps,rows,p
def pe(b):
    must(bounds(b,0,2)==b"MZ","DOS header")
    p=uint(b,0x3c,4);must(bounds(b,p,4)==b"PE\0\0","PE signature")
    coff=p+4;op=coff+20;magic=uint(b,op,2)
    must(magic in (0x10b,0x20b),"PE optional header")
    dirs=op+(96 if magic==0x10b else 112);sec=op+uint(b,coff+16,2)
    must(dirs+15*8<=sec and uint(b,dirs-4,4)>=15,"PE directory inventory")
    sections=[]
    for j in range(uint(b,coff+2,2)):
        k=sec+40*j
        sections.append((uint(b,k+12,4),uint(b,k+20,4),uint(b,k+16,4)))
    def off(rva,size):
        found=[raw+rva-va for va,raw,n in sections if va<=rva and rva-va<=n-size]
        must(len(found)==1,"unique RVA mapping")
        bounds(b,found[0],size);return found[0]
    cli=off(uint(b,dirs+14*8,4),uint(b,dirs+14*8+4,4))
    mdlen=uint(b,cli+12,4);md=off(uint(b,cli+8,4),mdlen)
    st=streams(b,md,md+mdlen)
    g,ng=st["#GUID"];must(ng==16,"single MVID GUID")
    heaps,rows,q=tables(b,*st["#~"])
    si=4 if heaps&1 else 2;gi=4 if heaps&2 else 2
    must(rows.get(0)==1 and uint(b,q+2+si,gi)==1,"actual Module.Mvid GUID index")
    dbsz=uint(b,dirs+6*8+4,4);db=off(uint(b,dirs+6*8,4),dbsz)
    must(dbsz==3*28,"exact three reproducible debug entries")
    ds={}
    for q in range(db,db+dbsz,28):
        typ=uint(b,q+12,4);n=uint(b,q+16,4);rva=uint(b,q+20,4);ptr=uint(b,q+24,4)
        must(typ not in ds,"duplicate debug type")
        if n:must(off(rva,n)==ptr,"mapped debug data")
        else:must(rva==ptr==0,"empty debug record")
        ds[typ]=(q,n,ptr)
    must(set(ds)=={2,16,19} and ds[16][1:]==(0,0),"CodeView, checksum, reproducible")
    cv,cn,cp=ds[2];cq,nn,np=ds[19]
    must(cn>=25 and bounds(b,cp,4)==b"RSDS" and uint(b,cp+20,4)==1
         and b[cp+cn-1]==0 and nn==39 and bounds(b,np,7)==b"SHA256\0","debug data format")
    spans={"timestamp":(coff+4,4),"mvid":(g,16),"codeViewStamp":(cv+4,4),
           "codeViewGuid":(cp+4,16),"pdbChecksum":(np+7,32)}
    ident=bounds(b,coff+4,4)+bounds(b,op+56,4)+bounds(b,g,16)
    return {"spans":spans,"reference":ident,"pdbID":bounds(b,cp+4,16)+bounds(b,cv+4,4),
            "pdbHash":bounds(b,np+7,32)}
def pdb(b,info):
    st=streams(b,0,len(b));p,n=st["#Pdb"]
    must(n>=32 and bounds(b,p,20)==info["pdbID"],"PDB identity matches CodeView")
    digest=hashlib.sha256(b[:p]+bytes(20)+b[p+20:]).digest()
    must(digest==info["pdbHash"],"actual deterministic PDB checksum")
    expected=bytearray(digest[:20]);expected[7]=(expected[7]&15)|64;expected[8]=(expected[8]&63)|128;expected[19]|=128
    must(bytes(expected)==info["pdbID"],"PDB derived ID")
    mask=uint(b,p+24,8);o=p+32;external={}
    for t in range(64):
        if mask>>t&1:
            external[t]=uint(b,o,4);o+=4
    must(o==p+n,"external table count exact")
    tr,tn=st["#~"];heaps,rows,q=tables(b,tr,tn)
    must(set(rows)<=set(range(48,56)) and 55 in rows,"portable debug tables")
    counts={**external,**rows}
    si=4 if heaps&1 else 2;gi=4 if heaps&2 else 2;bi=4 if heaps&4 else 2
    ix=lambda t:4 if counts.get(t,0)>=65536 else 2
    has=(6,4,1,2,8,9,10,0,14,23,20,17,26,27,32,35,38,39,40,42,44,43,48,50,51,52,53)
    ci=4 if max(counts.get(t,0) for t in has)>=2048 else 2
    lengths={48:bi+gi+bi+gi,49:ix(48)+bi,50:ix(6)+ix(53)+ix(51)+ix(52)+8,
             51:4+si,52:si+bi,53:ix(53)+bi,54:ix(6)*2,55:ci+gi+bi}
    for t in range(48,55):q+=rows.get(t,0)*lengths[t]
    must(q+rows[55]*lengths[55]<=tr+tn,"bounded custom debug info")
    go,gn=st["#GUID"];bo,bn=st["#Blob"];ids=[]
    target=uuid.UUID("7e4d4708-096e-4c5c-aeda-cb10ba6a740d").bytes_le
    for j in range(rows[55]):
        x=q+j*lengths[55];parent=uint(b,x,ci);kind=uint(b,x+ci,gi);value=uint(b,x+ci+gi,bi)
        must(1<=kind<=gn//16,"custom debug GUID index")
        if bounds(b,go+16*(kind-1),16)==target:
            must(parent==(1<<5)|7 and 1<=value<bn,"module compilation references")
            ids.append(value)
    must(len(ids)==1,"unique CompilationMetadataReferences")
    i=bo+ids[0];v=uint(b,i,1)
    if v<128:n=v;i+=1
    elif v<192:n=((v&63)<<8)|uint(b,i+1,1);i+=2
    else:
        must(v<224,"compressed blob length")
        n=((v&31)<<24)|int.from_bytes(bounds(b,i+1,3),"big");i+=4
    end=i+n;must(end<=bo+bn,"bounded compilation reference blob")
    refs={}
    while i<end:
        z=b.index(0,i,end);name=b[i:z].decode("utf-8");i=z+1
        z=b.index(0,i,end);alias=b[i:z].decode("utf-8");i=z+1
        flags=uint(b,i,1);i+=1
        must(name and flags<4 and i+24<=end and name not in refs,"reference record")
        refs[name]={"offset":i,"identity":bounds(b,i,24),"alias":alias,"flags":flags};i+=24
    must(i==end,"reference blob end")
    return {"idSpan":(p,20),"references":refs}
def mask(b,spans):
    c=bytearray(b);last=0
    for o,n in sorted(spans.values()):
        must(o>=last and 0<=o<=len(c)-n,"disjoint bounded identity fields")
        c[o:o+n]=bytes(n);last=o+n
    return bytes(c)
IDENTITY_LIBS=("SA.Motion","SA.Animation","SA.Shape","SA.Animation.Content","SA.Animation.Tests")
def identity_inputs(directory):
    d=pathlib.Path(directory)
    return {n:{k:(d/(n+"."+k)).read_bytes() for k in ("dll","pdb")} for n in IDENTITY_LIBS}
def compare_identity_only(main_dir,other_dir):
    """Compare ordinary outputs without modifying them; retain raw hashes and exact identity fields."""
    return identity_pair_bytes(identity_inputs(main_dir),identity_inputs(other_dir))
def identity_pair_bytes(main,other):
    libs=IDENTITY_LIBS
    downstream={"SA.Motion":set(),"SA.Animation":{"SA.Motion"},
                "SA.Shape":{"SA.Motion","SA.Animation"},
                "SA.Animation.Content":{"SA.Motion","SA.Animation","SA.Shape"},
                "SA.Animation.Tests":{"SA.Motion","SA.Animation","SA.Shape","SA.Animation.Content"}}
    data=[]
    for d in (main,other):
        x={}
        for n in libs:
            dll=d[n]["dll"];pb=d[n]["pdb"];pi=pe(dll);pp=pdb(pb,pi)
            x[n]={"dll":dll,"pdb":pb,"pe":pi,"debug":pp}
        for n,z in x.items():
            refs=z["debug"]["references"]
            local={k[:-4] for k in refs if k.endswith(".dll") and k[:-4] in libs}
            must(local==downstream[n],("exact local dependency set",n,sorted(local)))
            for dep in local:
                ref=refs[dep+".dll"]
                must(ref["identity"]==x[dep]["pe"]["reference"] and ref["flags"]==1 and not ref["alias"],("exact reference implementation identity",n,dep))
        data.append(x)
    a,b=data;report={}
    for n in libs:
        x,y=a[n],b[n]
        r={"raw":[[hashlib.sha256(z[k]).hexdigest() for k in ("dll","pdb")] for z in (x,y)],
           "referenceIdentities":[z["pe"]["reference"].hex() for z in (x,y)]}
        if n=="SA.Motion":
            must(x["dll"]==y["dll"] and x["pdb"]==y["pdb"],"Motion output changed")
        elif n=="SA.Animation":
            must(x["dll"]!=y["dll"],"expected actual evaluator implementation delta")
        else:

            pdsp=[]
            for z,d in ((x,a),(y,b)):
                refs=z["debug"]["references"]
                local={k[:-4] for k in refs if k.endswith(".dll") and k[:-4] in libs}
                must(local==downstream[n],("changed consumer's local dependency set",n,sorted(local)))
                spans={"pdbID":z["debug"]["idSpan"]}
                for dep in sorted(local):
                    ref=refs[dep+".dll"]
                    must(ref["identity"]==d[dep]["pe"]["reference"] and ref["flags"]==1 and not ref["alias"],("exact referenced implementation PE identity",n,dep))
                    spans[dep]=(ref["offset"],24)
                pdsp.append(spans)
            ps=x["pe"]["spans"];qs=y["pe"]["spans"]
            must(ps==qs and pdsp[0]==pdsp[1],"same structured identity offsets")
            must(mask(x["dll"],ps)==mask(y["dll"],qs),("nonidentity DLL bytes changed",n))
            must(mask(x["pdb"],pdsp[0])==mask(y["pdb"],pdsp[1]),("nonidentity PDB bytes changed",n))
            r["dllIdentityFields"]={k:list(v) for k,v in ps.items()};r["pdbIdentityFields"]={k:list(v) for k,v in pdsp[0].items()}
            r["differingBytes"]=[sum(m!=q for m,q in zip(x[k],y[k])) for k in ("dll","pdb")]
        report[n]=r
    return report


def sdk_analyzer_home(sdk_root,version):
    return sdk_root/'sdk'/version/'Sdks/Microsoft.NET.Sdk'
def sdk_analyzer_alias(value,sdk_root,version):
    home=sdk_analyzer_home(sdk_root,version)
    expected={str(home/'targets/../analyzers'/n):home/'analyzers'/n for n in SDK_ANALYZER_NAMES}
    return expected.get(value)
def compiler_ancestry(boundary,path,leaf_file):
    check(path.is_absolute() and boundary.is_absolute() and path.is_relative_to(boundary),'compiler boundary')
    st=boundary.lstat();check(stat.S_ISDIR(st.st_mode) and boundary.resolve(strict=True)==boundary,'canonical compiler root')
    here=boundary;parts=path.relative_to(boundary).parts
    check(parts and all(x not in ('.','..','') for x in parts),'compiler path components')
    for i,name in enumerate(parts):
        here=here/name;it=here.lstat()
        regular=stat.S_ISREG(it.st_mode) if leaf_file and i==len(parts)-1 else stat.S_ISDIR(it.st_mode)
        check(regular and it.st_dev==st.st_dev and it.st_uid==st.st_uid,'regular nonlink compiler ancestry')
    check(here.resolve(strict=True)==here,'canonical compiler leaf')
def compiler_file(module,source,value,pref):
    rawpath=P(value);lexical=rawpath if rawpath.is_absolute() else module/rawpath
    alias=sdk_analyzer_alias(value,sdk,SDKVER) if pref=='/analyzer:' else None
    path=alias if alias is not None else lexical
    roots=[r for r in (sdk,feed,source) if path.is_relative_to(r)]
    label=re.sub(r'[^A-Za-z0-9._-]','?',path.name)[:96]
    receipt=(pref.rstrip(':'),label,sha(value.encode()),'sdk' if path.is_relative_to(sdk) else 'feed' if path.is_relative_to(feed) else 'source' if path.is_relative_to(source) else 'outside')
    try:
        check(len(roots)==1 and path.resolve(strict=True)==path,'canonical declared compiler root')
        compiler_ancestry(roots[0],path,True)
        if alias is not None:
            home=sdk_analyzer_home(sdk,SDKVER)
            compiler_ancestry(sdk,home/'targets',False)
            check(lexical.resolve(strict=True)==path,'exact SDK targets-parent alias')
        home=sdk_analyzer_home(sdk,SDKVER)
        if path.parent==home/'analyzers' and path.name in SDK_ANALYZER_NAMES:
            target=home/'targets/Microsoft.NET.Sdk.Analyzers.targets'
            compiler_ancestry(sdk,target,True)
            check(digest(target)==SDK_ANALYZER_TARGET_SHA and digest(path)==sdk_receipt['sdkFiles'][str(path.relative_to(sdk))],'sealed exact SDK analyzer/target')
        return path,digest(path),path.name if alias is not None else None
    except (OSError,RuntimeError,KeyError,ValueError):
        raise RuntimeError(('exact compiler file reference',receipt,'noncanonical' if lexical!=path or '..' in lexical.parts else 'canonical')) from None
def sdk_inventory():
    files=['dotnet','sdk/'+SDKVER+'/Roslyn/bincore/csc.dll','sdk/'+SDKVER+'/Roslyn/bincore/Microsoft.CodeAnalysis.dll','sdk/'+SDKVER+'/Roslyn/bincore/Microsoft.CodeAnalysis.CSharp.dll','sdk/'+SDKVER+'/Microsoft.NETCoreSdk.BundledVersions.props','shared/Microsoft.NETCore.App/'+RUNTIME+'/libcoreclr.so','shared/Microsoft.NETCore.App/'+RUNTIME+'/libclrjit.so','shared/Microsoft.NETCore.App/'+RUNTIME+'/libhostpolicy.so','host/fxr/'+RUNTIME+'/libhostfxr.so']
    home=sdk_analyzer_home(sdk,SDKVER);targets=home/'targets/Microsoft.NET.Sdk.Analyzers.targets'
    compiler_ancestry(sdk,targets,True);raw(targets,SDK_ANALYZER_TARGET_SHA)
    files.append(str(targets.relative_to(sdk)))
    for n in SDK_ANALYZER_NAMES:
        p=home/'analyzers'/n;compiler_ancestry(sdk,p,True);check(raw(p).startswith(b'MZ'),'actual SDK analyzer image');files.append(str(p.relative_to(sdk)))
    native='sdk/'+SDKVER+'/Roslyn/bincore/csc'
    if not absent(sdk/native):
        check(raw(sdk/native).startswith(b'\x7fELF') and os.access(sdk/native,os.X_OK),'actual native csc apphost');files.append(native)
    check(raw(sdk/'dotnet').startswith(b'\x7fELF') and raw(sdk/'sdk'/SDKVER/'Roslyn/bincore/csc.dll').startswith(b'MZ'),'actual isolated native host and managed compiler image')
    return {n:digest(sdk/n) for n in files}
def sdk_check():
    check(sdk.is_dir() and sdk.resolve()==sdk and sdk.stat().st_uid==os.getuid() and os.environ.get('DOTNET_ROOT')==str(sdk),'isolated SDK root')
    check(sdk/'dotnet'==dot and dot.is_file() and os.access(dot,os.X_OK),'exact executable')
    actual={}
    for name,argv in [('version',['--version']),('sdks',['--list-sdks']),('runtimes',['--list-runtimes']),('info',['--info'])]:
        rec,log=run('sdk-'+name,[dot,*argv],root,deadline=45,active_required=False)
        actual[name]=(raw(log).decode(),rec['stdoutSHA256'])
    check(actual['version'][0].strip()==SDKVER and actual['sdks'][0].splitlines()==[f'{SDKVER} [{sdk}/sdk]'],'actual SDK selection')
    runtimes=actual['runtimes'][0].splitlines()
    check(runtimes and f'Microsoft.NETCore.App {RUNTIME} [{sdk}/shared/Microsoft.NETCore.App]' in runtimes and all(re.fullmatch(r'Microsoft\.(?:NETCore|AspNetCore)\.App '+re.escape(RUNTIME)+r' \['+re.escape(str(sdk))+r'/shared/Microsoft\.(?:NETCore|AspNetCore)\.App\]',x) for x in runtimes) and len(set(runtimes))==len(runtimes),'isolated runtime selection')
    props=ET.fromstring(raw(sdk/'sdk'/SDKVER/'Microsoft.NETCoreSdk.BundledVersions.props'))
    links=[e.attrib['ILLinkPackVersion'] for e in props.iter('KnownILLinkPack') if e.attrib.get('TargetFramework')=='net10.0' and e.attrib.get('Include')=='Microsoft.NET.ILLink.Tasks']
    check(len(links)==1 and re.fullmatch(r'10\.0\.\d+',links[0]),'SDK exact ILLink pack')
    ns=sdk/'packs/NETStandard.Library.Ref/2.1.0/ref/netstandard2.1'
    check(absent(ns) or ns.is_dir() and ns.resolve()==ns,'SDK reference pack location')
    ns_image=None if absent(ns) else {p.name:digest(p) for p in ns.iterdir() if p.is_file() and p.suffix=='.dll'}
    check(ns_image is None or len(ns_image)>0,'actual installed NS reference pack')
    return {'sdk':SDKVER,'runtime':RUNTIME,'sdkRoot':str(sdk),'runtimePath':str(sdk/'shared/Microsoft.NETCore.App'/RUNTIME),'sdkFiles':sdk_inventory(),'logs':{k:v[1] for k,v in actual.items()},'ilLinkVersion':links[0],'nsReferencePack':ns_image}
def module_path(source,name):return source/('tests' if name==TEST else 'src')/name
def seal(path):
    result={}
    for p in path.rglob('*'):
        check(not p.is_symlink(),'unexpected product link')
        if p.is_file():result[p.relative_to(path).as_posix()]=digest(p)
        else:check(p.is_dir(),'nonregular product carrier')
    check(result,'empty file inventory');return result
def package_entry(ident,content=None,files=None):
    name,version=ident.lower().split('/')
    check(re.fullmatch(r'[a-z0-9._-]+',name) and re.fullmatch(r'[0-9][a-z0-9.+-]*',version),'package id/version')
    path=feed/name/version;archive=path/(name+'.'+version+'.nupkg')
    h=digest(archive)
    if archive.name in ARCHIVE_PINS:check(h==ARCHIVE_PINS[archive.name],'exact public archive '+archive.name)
    else:check(ident.lower()=='microsoft.net.illink.tasks/'+sdk_receipt['ilLinkVersion'],'only actual SDK ILLink package may differ from prior raw pin')
    meta=doc(path/'.nupkg.metadata')
    sidecar=raw(archive.with_name(archive.name+'.sha512')).decode().strip()
    with archive.open('rb') as f:actual_raw=base64.b64encode(hashlib.file_digest(f,'sha512').digest()).decode()
    code=meta.get('contentHash')
    check(sidecar==actual_raw and isinstance(code,str) and re.fullmatch(r'[A-Za-z0-9+/]{86}==',code) and meta.get('source')=='https://api.nuget.org/v3/index.json','actual raw archive SHA512 and distinct canonical package metadata')
    if content is not None:check(code==content,'canonical package graph content hash')
    if files is not None:
        check(all((path/safe_rel(n)).is_file() and (path/n).resolve()==path/n for n in files),'actual graph package files')
    with zipfile.ZipFile(archive) as z:
        check(z.testzip() is None,'archive CRC')
        for n in z.namelist():
            if n.endswith('/') or n in ('[Content_Types].xml','_rels/.rels') or n.startswith('package/services/metadata/'):continue
            from urllib.parse import unquote
            name2=unquote(n);rel=safe_rel(name2);p=path/rel
            if p.suffix.lower()=='.nuspec':p=path/(name+'.nuspec')
            check(p.is_file() and p.resolve()==p and raw(p)==z.read(n),'archive-extracted file '+archive.name+'/'+name2)
    return {'archive':h,'archiveSHA512':actual_raw,'contentHash':code,'metadata':digest(path/'.nupkg.metadata'),'files':jhash(seal(path))}
def package_inventory(source,expected):
    actual=set()
    for p in feed.iterdir():
        check(p.is_dir() and not p.is_symlink(),'unexpected package cache entry')
        for ver in p.iterdir():
            check(ver.is_dir() and not ver.is_symlink(),'unexpected package version')
            actual.add(p.name+'/'+ver.name)
    check(actual==set(expected),'exact restored package cache census')
    return {k:package_entry(k) for k in sorted(actual)}
def rebind_compile_input(value,source,run_source):
    if source==run_source:return value
    p=P(value)
    if p.is_absolute() and p.is_relative_to(run_source):
        rel=p.relative_to(run_source)
        check(str(p)==value and rel.parts and all(k not in ('.','..','') for k in rel.parts),'exact recorded logical compile-root path')
        return str(source/rel)
    check(not (p.is_absolute() and p.is_relative_to(source)),'recorded raw input unexpectedly names archived physical path')
    return value
def graphs(source,tfm,run_source=None):
    logical=source if run_source is None else run_source
    rows={};raw_hashes={};needed={}
    lock=doc(module_path(source,TEST)/'packages.lock.json')['dependencies']['net10.0']
    locked={k.lower():v for k,v in lock.items() if v['type']!='Project'}
    check(len(locked)==13,'exact test lock census')
    pinned={k+'/'+v['resolved'].lower():v['contentHash'] for k,v in locked.items()}
    illink='microsoft.net.illink.tasks/'+sdk_receipt['ilLinkVersion']
    downloaded=sdk_receipt['nsReferencePack'] is None
    for name in MODULES:
        module=module_path(source,name);logical_module=module_path(logical,name);project=logical_module/(name+'.csproj');path=module/'obj/project.assets.json';a=doc(path);raw_hashes[name]=digest(path)
        expect={'net10.0'} if name==TEST else set(TFMS) if tfm=='net10.0' else {'netstandard2.1'}
        r=a['project']['restore'];fr=a['project']['frameworks']
        check(set(a['targets'])==set(fr)==set(r['frameworks'])==expect,'actual graph frameworks '+name)
        check(r.get('projectPath')==r.get('projectUniqueName')==str(project) and r.get('projectName')==name and P(r.get('outputPath',''))==logical_module/'obj' and P(r.get('packagesPath',''))==feed and {P(k) for k in a['packageFolders']}=={feed},'actual graph project/package/output identity '+name)
        check(r.get('projectStyle')=='PackageReference' and r.get('configFilePaths')==[str(config)] and set(r.get('sources',{}))=={'https://api.nuget.org/v3/index.json'} and set(r['originalTargetFrameworks'])==expect and not r.get('fallbackFolders') and not a.get('logs'),'exact graph source and no fallback/logs '+name)
        check(r.get('restoreLockProperties',{}).get('restoreLockedMode') is True and r.get('warningProperties',{}).get('allWarningsAsErrors') is True,'locked warnings-as-errors graph')
        check(set(r['frameworks'])==expect,'restore TFM set')
        for target, rf in r['frameworks'].items():
            wanted={str(module_path(logical,k)/(k+'.csproj')) for k in DIRECT[name]}
            refs=rf.get('projectReferences',{})
            check(set(refs)==wanted and all(k==v['projectPath'] for k,v in refs.items()),'exact direct references '+name)
        actual_packages={k.lower():v for k,v in a['libraries'].items() if v['type']=='package'}
        want=set(pinned) if name==TEST else {illink} if tfm=='net10.0' else set()
        actual_projects={k:v for k,v in a['libraries'].items() if v['type']=='project'}
        expected_projects={k+'/'+VER[k] for k in TRANS[name]}
        check(set(actual_packages)==want and set(actual_projects)==expected_projects and len(a['libraries'])==len(actual_packages)+len(actual_projects),'exact package/project graph '+name)
        for ident,v in actual_projects.items():
            k=ident.split('/')[0];ref=module_path(source,k)/(k+'.csproj')
            check((module/rebind_compile_input(v['path'],source,logical)).resolve()==ref and (module/rebind_compile_input(v['msbuildProject'],source,logical)).resolve()==ref,'resolved project source '+ident)
        for ident,v in actual_packages.items():
            check(v['path']==ident,'package path')
            needed[ident]=package_entry(ident,pinned.get(ident,v['sha512']),v['files'])
            check(v['sha512']==needed[ident]['contentHash'],'graph/package content identity')
        for target,framework in fr.items():
            dl=framework.get('downloadDependencies',[])
            want_dl=[{'name':'NETStandard.Library.Ref','version':'[2.1.0, 2.1.0]'}] if target=='netstandard2.1' and downloaded else []
            check(dl==want_dl,'exact reference pack downloads '+name)
            if dl:needed['netstandard.library.ref/2.1.0']=package_entry('netstandard.library.ref/2.1.0')
            t=a['targets'][target]
            selected=tfm if name==TEST else target
            stamp='.NETCoreApp,Version=v10.0' if selected=='net10.0' else '.NETStandard,Version=v2.1'
            check({k for k,v in t.items() if v['type']=='project'}==expected_projects and all(v['framework']==stamp for v in t.values() if v['type']=='project'),'exact linked library TFM '+name)
            target_packages={k.lower() for k,v in t.items() if v['type']=='package'}
            check(target_packages==(set(pinned) if name==TEST else {illink} if target=='net10.0' else set()),'exact target packages '+name)
        rows[name]=jhash(normalized(a,logical))
    return {'normalized':rows,'raw':raw_hashes,'needed':needed}
def compiler_paths(source,tfm,log,role,run_source=None):
    logical=source if run_source is None else run_source
    text=raw(log).decode();check(re.findall(r'(?m)^\s*(\d+) Warning\(s\)\s*$',text)==['0'] and re.findall(r'(?m)^\s*(\d+) Error\(s\)\s*$',text)==['0'] and text.count('Build succeeded.')==1 and not re.search(r'(?im)\b(?:warning|error)\s+[A-Z]+\d+\s*:',text),'actual clean ordinary compilation')
    csc=sdk/'sdk'/SDKVER/'Roslyn/bincore/csc';csc_dll=csc.with_suffix('.dll')
    found={}
    for line in text.splitlines():
        if '/Roslyn/bincore/csc' not in line or '/noconfig' not in line:continue
        args=shlex.split(line.strip())
        if args[0]==str(csc):
            check(str(csc.relative_to(sdk)) in sdk_receipt['sdkFiles'] and os.access(csc,os.X_OK) and digest(csc)==sdk_receipt['sdkFiles'][str(csc.relative_to(sdk))],'actual sealed native compiler launcher');argv=args[1:]
        elif args[:3]==[str(dot),'exec',str(csc_dll)]:
            check(digest(csc_dll)==sdk_receipt['sdkFiles'][str(csc_dll.relative_to(sdk))] and digest(dot)==sdk_receipt['sdkFiles']['dotnet'],'actual sealed managed compiler launcher');argv=args[3:]
        else:raise RuntimeError('unexpected compiler launcher')
        outs=[a[len('/out:'):] for a in argv if a.startswith('/out:')]
        check(len(outs)==1,'actual compiler output')
        name=P(outs[0]).stem;check(name in MODULES and name not in found,'exact one invocation per project')
        module=module_path(source,name);target='net10.0' if name==TEST else tfm
        def resolve(p):
            p=P(rebind_compile_input(p,source,logical));return p if p.is_absolute() else module/p
        check(resolve(outs[0])==module/'obj/Release'/target/(name+'.dll') and '/optimize+' in argv and '/warnaserror+' in argv and '/deterministic+' in argv and '/noconfig' in argv and not any(a.startswith('@') or a in ('/optimize-','/checked+') for a in argv),'ordinary exact compiler settings')
        defines=[a[len('/define:'):].split(';') for a in argv if a.startswith('/define:')]
        check(len(defines)==1 and 'RELEASE' in defines[0] and 'DEBUG' not in defines[0] and ('SA_LIBRARY_NETSTANDARD' in defines[0])==(tfm=='netstandard2.1') and ('NET10_0' if target=='net10.0' else 'NETSTANDARD2_1') in defines[0],'ordinary compiler target defines')
        actual_sources=[resolve(a) for a in argv if a.endswith('.cs') and not a.startswith(('/analyzer:','/reference:','/embed:'))]
        sel={**selected_base,**common_rows,canonical:variants[role]}
        tracked={source/n for n in sel if n.endswith('.cs') and (source/n).is_relative_to(module)}
        stamp='.NETCoreApp,Version=v10.0' if target=='net10.0' else '.NETStandard,Version=v2.1'
        obj=module/'obj/Release'/target
        generated={obj/(name+'.AssemblyInfo.cs'),obj/(stamp+'.AssemblyAttributes.cs')}
        if name==TEST:
            generated.add(obj/(name+'.GlobalUsings.g.cs'))
            generated.add(feed/'microsoft.net.test.sdk/18.0.0/build/net8.0/Microsoft.NET.Test.Sdk.Program.cs')
        check(len(actual_sources)==len(set(actual_sources)) and set(actual_sources)==tracked|generated,('exact actual compiler source set',name,sorted(str(x) for x in set(actual_sources)^(tracked|generated))))
        source_hash={str(p):digest(p) for p in actual_sources}
        refs={};analyzers={};aliases=[]
        for a in argv:
            pref='/reference:' if a.startswith('/reference:') else '/analyzer:' if a.startswith('/analyzer:') else None
            if pref is None:continue
            v=a[len(pref):];p,h,alias=compiler_file(module,source,rebind_compile_input(v,source,logical),pref)
            if alias is not None:aliases.append(alias)
            dst=refs if pref=='/reference:' else analyzers
            check(str(p) not in dst,'duplicate compiler file');dst[str(p)]=h
        required={k+'.dll' for k in TRANS[name]}
        local={P(p).name for p in refs if P(p).is_relative_to(source)}
        check(local==required,'actual compiler project reference census '+name)
        for p in refs:
            pp=P(p)
            if not pp.is_relative_to(source):continue
            dep=pp.stem;d=module_path(source,dep)
            check(pp in {d/'obj/Release'/tfm/'ref'/pp.name,d/'obj/Release'/tfm/'refint'/pp.name,d/'bin/Release'/tfm/pp.name,d/'obj/Release'/tfm/pp.name},'exact same-arm project reference '+dep)
        found[name]={'argvSHA256':sha(line.encode()),'normalizedArgs':jhash(normalized(argv,logical)),'sourceCount':len(actual_sources),'sourceInputs':jhash(normalized(source_hash,source)),'referenceCount':len(refs),'referenceInputs':jhash(normalized(refs,source)),'analyzerInputs':jhash(normalized(analyzers,source)),'sdkAnalyzerAliases':sorted(aliases)}
    check(set(found)==set(MODULES),'real compiler execution census')
    return found
def product_hashes(source,tfm,host):
    hashes={}
    for name in LIBS:
        f=module_path(source,name)/'bin/Release'/tfm/(name+'.dll')
        check(digest(f)==digest(host/f.name) and digest(f.with_suffix('.pdb'))==digest((host/f.name).with_suffix('.pdb')),'actual library carrier '+name)
        stamps={'net10.0':b'.NETCoreApp,Version=v10.0','netstandard2.1':b'.NETStandard,Version=v2.1'}
        b=raw(f);check([n for n,v in stamps.items() if v in b]==[tfm],'actual library target stamp '+name)
        hashes[name]=digest(f)
    deps=doc(host/(TEST+'.deps.json'));rt=deps['runtimeTarget']['name']
    check(rt=='.NETCoreApp,Version=v10.0','host runtime target')
    ls={k.split('/')[0]:v.get('runtime',{}) for k,v in deps['targets'][rt].items() if k.startswith('SA.')}
    check(set(ls)==set(LIBS)|{TEST} and all(set(v)=={n+'.dll'} for n,v in ls.items()),'actual runtime libraries')
    test=host/(TEST+'.dll');check(b'.NETCoreApp,Version=v10.0' in raw(test) and b'.NETStandard,Version=v2.1' not in raw(test),'actual test host target')
    for name,rel in [('xunit.runner.visualstudio.testadapter.dll','xunit.runner.visualstudio/3.1.5/build/net8.0/xunit.runner.visualstudio.testadapter.dll'),('testhost.dll','microsoft.testplatform.testhost/18.0.0/lib/net8.0/testhost.dll')]:
        check(digest(host/name)==digest(feed/rel),'actual locked adapter/testhost carrier '+name)
    return hashes
def runtime_trace(path,host,run_host=None):
    logical=host if run_host is None else run_host
    check(path.stat().st_size<=TRACE_MAX,'bounded host trace');s=raw(path).decode();lines=s.splitlines()
    want=str(sdk/'shared/Microsoft.NETCore.App'/RUNTIME)
    fx=re.findall(r'(?m)^Chose FX version \[([^\]\r\n]+)\]$',s)
    check(fx and set(fx)=={want},'actual selected FX')
    app=str(logical/'testhost.dll')
    args=[(i,x) for i,x in enumerate(lines) if x.startswith('-- arguments_t:') and f"mgd_app='{app}'" in x]
    launch=[(i,x) for i,x in enumerate(lines) if x.startswith('Launch host:') and f'app: {app}, argc: ' in x]
    check(len(args)==len(launch)==1 and args[0][0]<launch[0][0],'actual held testhost invocation')
    check(args[0][1]==f"-- arguments_t: app_root='{logical}/' deps='{logical/(TEST+'.deps.json')}' mgd_app='{app}'" and launch[0][1].startswith(f"Launch host: {dot}, app: {app}, argc: "),'exact testhost arguments, launcher and deps')
    check(not any(x.startswith('Launch host:') and re.search(r'app: [^,]+/testhost\.dll, argc:',x) and f'app: {app}, argc:' not in x for x in lines),'no foreign testhost')
    for n in ['testhost.dll',*(k+'.dll' for k in MODULES)]:
        entries=[x.split(', AssemblyVersion:',1)[0] for x in lines if x.startswith('Adding tpa entry: ') and x.split(', AssemblyVersion:',1)[0].endswith('/'+n)]
        check(entries and set(entries)=={'Adding tpa entry: '+str(logical/n)},'actual testhost TPA '+n)
    check(str(logical/(TEST+'.dll')) in s,'actual test image in host trace')
    return {'selectedFx':want,'host':app,'deps':str(logical/(TEST+'.deps.json')),'tpAs':{n:digest(host/n) for n in ['testhost.dll',*(k+'.dll' for k in MODULES)]},'traceSHA256':digest(path)}


def quick_trx(path,role,code):
    b=raw(path);check(0<len(b)<5*1024**2 and b'<!DOCTYPE' not in b,'bounded result')
    e=ET.fromstring(b);rows=e.findall('./{*}Results/{*}UnitTestResult')
    actual={q.attrib.get('testName'):q.attrib.get('outcome') for q in rows}
    expected={q['display']:q['expect'][role] for q in cases['cases']}
    check(len(rows)==len(actual)==115 and actual==expected and code==int(role=='e497'),'focused result set before next arm')
def stable_packages(old,needed,source):
    union={**old,**needed}
    check(all(old[k]==v for k,v in needed.items() if k in old),'earlier package carrier changed')
    now=package_inventory(source,union)
    check(now==union,'actual package bytes unchanged')
    return now
def image_hold(a,b,tfm,role,reason):
    global image_failure_details
    diff=sorted(p for p in set(a)|set(b) if a.get(p)!=b.get(p))
    check(all(safe_rel(p) for p in diff),'relative host output identity')
    delta=[{'path':p,'baselineSHA256':a.get(p),'candidateSHA256':b.get(p)} for p in diff]
    image_failure_details={'kind':'HOST_IMAGE_HOLD','role':role,'tfm':tfm,'reason':reason,'differentCount':len(delta),'differenceSHA256':jhash(delta),'differences':delta[:128],'complete':len(delta)<=128}
    raise RuntimeError((reason,'actual differing path count',len(delta),'see bounded HOLD.json hashes'))
def compare_images(first,current,tfm,role):
    a=first['snapshot'];b=current['snapshot']
    check(seal(first['host'])==a,'archived first image custody before comparison')
    if a.keys()!=b.keys():image_hold(a,b,tfm,role,'actual host file census')
    diff={p for p in a if a[p]!=b[p]}
    change={'SA.Animation.dll','SA.Animation.pdb'}
    if not change<=diff:image_hold(a,b,tfm,role,'actual independent evaluator image delta')
    extras=diff-change
    if not extras:return {'mode':'exact-nonproduct-bytes','different':sorted(diff)}
    allowed={n+ext for n in ('SA.Shape','SA.Animation.Content',TEST) for ext in ('.dll','.pdb')}
    if not (tfm=='netstandard2.1' and extras<=allowed):image_hold(a,b,tfm,role,'unexpected nonproduct host drift')
    try:identity=compare_identity_only(first['host'],current['host'])
    except (RuntimeError,ValueError,KeyError,IndexError):image_hold(a,b,tfm,role,'R9 structured NS identity-only comparison HOLD')
    return {'mode':'R9-structured-NS-identity-only','different':sorted(diff),'evidence':identity}
def file_identity(path,is_dir):
    st=path.lstat()
    check(path.resolve(strict=True)==path and (stat.S_ISDIR(st.st_mode) if is_dir else stat.S_ISREG(st.st_mode)) and st.st_dev==work.stat().st_dev and st.st_uid==os.getuid() and st.st_ino>0,'actual regular same-volume archive carrier')
    return {'dev':st.st_dev,'ino':st.st_ino,'uid':st.st_uid}
def image_identity(source,host):
    return {'source':file_identity(source,True),'host':file_identity(host,True),'assembly':file_identity(host/(TEST+'.dll'),False)}
def archive_arm(source,host,role,tfm,source_hash,snapshot,products,assembly,graph,compiled,trace_result,report,build_log,trace,test):
    archive=work/'build'/role/tfm;archived_host=module_path(archive,TEST)/'bin/Release/net10.0'
    check(source==work/'compile' and host==module_path(source,TEST)/'bin/Release/net10.0' and absent(archive),'fixed execution root and fresh archive')
    check(test['status']=='OK' and test['terminal'] is True and test['emptySessionScans']==2 and test['exit']==int(role=='e497'),'terminal held test before move')
    resources()
    before=image_identity(source,host);trx_sha=digest(report)
    check(snapshot==seal(host) and exact_source(source,role)==source_hash,'same live image and source before move')
    git(root,'worktree','move',source,archive)
    check(absent(source) and archive.resolve()==archive and archived_host.resolve()==archived_host,'canonical same-volume archive relocation')
    after=image_identity(archive,archived_host);check(after==before,'archive inode identity preserved')
    check(exact_source(archive,role)==source_hash and snapshot==seal(archived_host) and product_hashes(archive,tfm,archived_host)==products and digest(archived_host/(TEST+'.dll'))==assembly,'full archive source/host recheck')
    check(graphs(archive,tfm,source)==graph and compiler_paths(archive,tfm,build_log,role,source)==compiled,'exact stored logical-path graph/compiler replay against archived bytes')
    check(runtime_trace(trace,archived_host,host)==trace_result and digest(report)==trx_sha and raw(trace.parent/'test.exit')==(str(test['exit'])+'\n').encode(),'exact logical execution trace and unchanged raw result/exit')
    resources()
    move={'fromSource':str(source),'toSource':str(archive),'fromHost':str(host),'toHost':str(archived_host),'before':before,'after':after,'sourceSHA256':source_hash,'hostDigest':jhash(snapshot),'graphDigest':jhash(graph),'compilerDigest':jhash(compiled),'runtimeTraceDigest':jhash(trace_result),'rawTrxSHA256':trx_sha}
    return archive,archived_host,move
def final_arm(rec):
    d=P(rec['source']);host=P(rec['host']);role=rec['role'];tfm=rec['tfm'];name=role+'-'+tfm
    run_source=P(rec['runSource']);run_host=P(rec['runHost']);move=rec['archiveMove']
    check(run_source==work/'compile' and run_host==module_path(run_source,TEST)/'bin/Release/net10.0' and absent(run_source) and d==work/'build'/role/tfm and host==module_path(d,TEST)/'bin/Release/net10.0','exact logical run root and immutable archived physical root')
    check(move=={'fromSource':str(run_source),'toSource':str(d),'fromHost':str(run_host),'toHost':str(host),'before':image_identity(d,host),'after':image_identity(d,host),'sourceSHA256':rec['sourceSHA256'],'hostDigest':rec['hostDigest'],'graphDigest':jhash(rec['graphs']),'compilerDigest':jhash(rec['compiler']),'runtimeTraceDigest':jhash(rec['runtimeTrace']),'rawTrxSHA256':rec['trx']},'terminal actual archive-move custody')
    check(exact_source(d,role)==rec['sourceSHA256'],'terminal source recheck')
    check(product_hashes(d,tfm,host)==rec['products'] and digest(host/(TEST+'.dll'))==rec['assembly'] and jhash(seal(host))==rec['hostDigest'],'terminal actual carrier recheck')
    g=graphs(d,tfm,run_source);check(g==rec['graphs'],'terminal graph/archive recheck')
    check(compiler_paths(d,tfm,rawdir/(name+'-build')/'stdout.log',role,run_source)==rec['compiler'],'terminal actual compiler recheck')
    loc=rawdir/name;check(raw(loc/'test.exit')==(str(rec['exit'])+'\n').encode(),'terminal actual decimal test exit');check(digest(loc/'test.log')==rec['stdoutSHA256'] and digest(loc/'hosttrace.log')==rec['hosttraceSHA256'] and runtime_trace(loc/'hosttrace.log',host,run_host)==rec['runtimeTrace'],'terminal actual host trace/log recheck')
    check(digest(out/(name+'.trx'))==rec['trx'],'terminal raw TRX recheck')
    quick_trx(out/(name+'.trx'),role,rec['exit'])
    for step in ('restore','build','test'):
        p=rawdir/(name if step=='test' else name+'-'+step)/'terminal.json'
        check(digest(p)==rec['processReceipts'][step] and doc(p)==rec['processes'][step],'terminal process receipt recheck')
    check(doc(out/(name+'.json'))==rec,'immutable arm receipt')
def main():
    global root,helper,temp,sdk,dot,work,out,home,rawdir,feed,tmp,config,env,affinity,global_deadline,cases,sdk_receipt,stage_owned,stage_id
    check(__debug__ and sys.platform=='linux' and os.uname().machine=='x86_64' and os.getuid()!=0 and len(sys.argv)==1,'approved Linux x64 ordinary invocation')
    os.umask(0o022)
    helper=P(__file__).absolute().parent;root=helper.parents[2]
    check(helper==root/'eng/scratch/tiny-pair-102' and helper.resolve()==helper and P.cwd().resolve()==root,'exact helper checkout directory')
    temp=P(os.environ['RUNNER_TEMP']);sdk=temp/'sa102-sdk';dot=sdk/'dotnet'
    check(temp.is_absolute() and temp.resolve()==temp and temp.is_dir() and temp.stat().st_uid==os.getuid() and not temp.is_relative_to(root) and root.stat().st_dev==temp.stat().st_dev,'fresh private hosted stage parent')
    work=temp/'sa102-work';out=temp/'sa102-proof'
    check(absent(work) and absent(out),'not fresh: no retries or overwrite')
    folder(work);folder(out);stage_owned=True
    stage_id={p:(p.stat().st_dev,p.stat().st_ino,p.stat().st_uid) for p in (temp,work,out)}
    ghsha=os.environ.get('GITHUB_SHA','');runid=os.environ.get('GITHUB_RUN_ID','');attempt=os.environ.get('GITHUB_RUN_ATTEMPT','')
    check(re.fullmatch(r'[0-9a-f]{40}',ghsha) and re.fullmatch(r'[1-9]\d*',runid) and attempt=='1' and os.environ.get('GITHUB_EVENT_NAME')=='push' and os.environ.get('GITHUB_REF')=='refs/heads/ci/102-matched-receipts-4b22','exact first-push run context')
    owner={'schema':1,'base':BASE,'githubSha':ghsha,'runId':runid,'runAttempt':attempt,'work':str(work),'workDev':stage_id[work][0],'workInode':stage_id[work][1],'workUID':stage_id[work][2],'out':str(out),'outDev':stage_id[out][0],'outInode':stage_id[out][1],'outUID':stage_id[out][2]}
    write(work/'sa102-owner.json',owner);owner_sha=digest(work/'sa102-owner.json')
    home=folder(work/'home');rawdir=folder(work/'raw');feed=folder(work/'packages');tmp=folder(work/'tmp')
    for n in ('cli-home','nuget-http','nuget-scratch','nuget-plugins','build'):folder(work/n)
    config=work/'NuGet.Config';exclusive(config,b'<?xml version="1.0" encoding="utf-8"?>\n<configuration><packageSources><clear/><add key="nuget.org" value="https://api.nuget.org/v3/index.json"/></packageSources><fallbackPackageFolders><clear/></fallbackPackageFolders></configuration>\n')
    env={'PATH':str(sdk)+':/usr/bin:/bin','DOTNET_ROOT':str(sdk),'DOTNET_ROOT_X64':str(sdk),'DOTNET_MULTILEVEL_LOOKUP':'0','HOME':str(home),'DOTNET_CLI_HOME':str(work/'cli-home'),'TMPDIR':str(tmp),'NUGET_PACKAGES':str(feed),'NUGET_HTTP_CACHE_PATH':str(work/'nuget-http'),'NUGET_SCRATCH':str(work/'nuget-scratch'),'NUGET_PLUGINS_CACHE_PATH':str(work/'nuget-plugins'),'DOTNET_CLI_TELEMETRY_OPTOUT':'1','DOTNET_NOLOGO':'1','DOTNET_SKIP_FIRST_TIME_EXPERIENCE':'1','DOTNET_CLI_WORKLOAD_UPDATE_NOTIFY_DISABLE':'true','DOTNET_CLI_DO_NOT_USE_MSBUILD_SERVER':'1','MSBUILDDISABLENODEREUSE':'1','UseSharedCompilation':'false','DOTNET_CLI_UI_LANGUAGE':'en-US','LANG':'C.UTF-8','LC_ALL':'C.UTF-8'}
    affinity=sorted(os.sched_getaffinity(0));global_deadline=time.monotonic()+20*60
    check(len(affinity)>0,'actual CPU affinity');resources()
    helper_hashes=load_inputs();helper_tree=git(root,'rev-parse','HEAD^{tree}');check(re.fullmatch(r'[0-9a-f]{40}',helper_tree),'actual helper tree');cases=doc(helper/'cases.json',CASES_SHA)
    check(cases['baseCommit']==BASE and len(cases['cases'])==115 and cases['filter']==FILTER,'authoritative exact cases')
    sdk_receipt=sdk_check();write(out/'sdk.json',sdk_receipt)
    package_state={};arms=[];prior_by_tfm={};all_products={t:set() for t in TFMS}
    for tfm in TFMS:
        opts=[] if tfm=='net10.0' else ['-p:SaLibraryFramework=netstandard2.1']
        for role in ROLES:
            name=role+'-'+tfm;source,source_hash=make_arm(role,tfm);project=module_path(source,TEST)/(TEST+'.csproj')
            check(all(absent(module_path(source,k)/n) for k in MODULES for n in ('bin','obj')),'fresh no prior build artifacts')
            restore,restore_log=run(name+'-restore',[dot,'restore',project,'--force','--locked-mode','--configfile',config,'--disable-parallel',*opts],source)
            check(not re.search(r'(?im)\b(?:warning|error)\s+[A-Z]+\d+\s*:',raw(restore_log).decode()),'actual clean restore')
            check(exact_source(source,role)==source_hash,'source after restore')
            g=graphs(source,tfm);package_state=stable_packages(package_state,g['needed'],source)
            build,build_log=run(name+'-build',[dot,'build',project,'--no-restore','-c','Release','--disable-build-servers','-m:1','-p:UseSharedCompilation=false','-v:normal',*opts],source)
            check(exact_source(source,role)==source_hash and graphs(source,tfm)==g,'source and graph after build')
            compiled=compiler_paths(source,tfm,build_log,role)
            host=module_path(source,TEST)/'bin/Release/net10.0'
            products=product_hashes(source,tfm,host);assembly=digest(host/(TEST+'.dll'));snapshot=seal(host)
            check(products['SA.Animation'] not in all_products[tfm],'genuine distinct product binaries');all_products[tfm].add(products['SA.Animation'])
            comparison=None
            current={'host':host,'snapshot':snapshot}
            if tfm in prior_by_tfm:
                first=prior_by_tfm[tfm]
                check(first['graphs']==g['normalized'] and first['args']=={n:v['normalizedArgs'] for n,v in compiled.items()},'same actual normalized graph/compiler arguments')
                comparison=compare_images(first,current,tfm,role)
            report=out/(name+'.trx');trace=rawdir/name/'hosttrace.log'
            check(absent(report) and absent(trace),'fresh test evidence')
            test,test_log=run(name,[dot,'test',project,'-c','Release','--no-build','--no-restore',*opts,'--results-directory',out,'--logger','trx;LogFileName='+report.name,'--filter',FILTER],source,deadline=180,trace=trace,expected=(1,) if role=='e497' else (0,))
            exclusive(rawdir/name/'test.exit',(str(test['exit'])+'\n').encode())
            quick_trx(report,role,test['exit'])
            trace_result=runtime_trace(trace,host)
            check(exact_source(source,role)==source_hash and graphs(source,tfm)==g and snapshot==seal(host) and product_hashes(source,tfm,host)==products and digest(host/(TEST+'.dll'))==assembly and sdk_inventory()==sdk_receipt['sdkFiles'],'actual arm postflight')
            package_state=stable_packages(package_state,g['needed'],source)
            receipts={k:digest(rawdir/(name if k=='test' else name+'-'+k)/'terminal.json') for k in ('restore','build','test')}
            archive,archived_host,move=archive_arm(source,host,role,tfm,source_hash,snapshot,products,assembly,g,compiled,trace_result,report,build_log,trace,test)
            if tfm not in prior_by_tfm:prior_by_tfm[tfm]={'host':archived_host,'snapshot':snapshot,'graphs':g['normalized'],'args':{n:v['normalizedArgs'] for n,v in compiled.items()}}
            arm={'role':role,'tfm':tfm,'tree':TREES[role],'runSource':str(source),'runHost':str(host),'source':str(archive),'sourceSHA256':source_hash,'host':str(archived_host),'archiveMove':move,'assembly':assembly,'products':products,'trx':digest(report),'exit':test['exit'],'runtime':RUNTIME,'stdoutSHA256':digest(test_log),'hosttraceSHA256':digest(trace),'runtimeTrace':trace_result,'graphs':g,'compiler':compiled,'hostDigest':jhash(snapshot),'independentImageComparison':comparison,'processReceipts':receipts,'processes':{'restore':restore,'build':build,'test':test},'managedOnly':True}
            write(out/(name+'.json'),arm);arms.append(arm)
            print('SA102_ARM',role,tfm,'exit',test['exit'],'product',products['SA.Animation'],'TRX',arm['trx'],flush=True)
    check(len(arms)==6 and all(len(v)==3 for v in all_products.values()) and absent(work/'compile') and len({(i['dev'],i['ino']) for a in arms for i in a['archiveMove']['after'].values()})==18,'complete six fresh same-root builds/tests and distinct immutable inode archives')
    check(sdk_inventory()==sdk_receipt['sdkFiles'] and doc(out/'sdk.json')==sdk_receipt and {n:digest(helper/n) for n in helper_hashes}==helper_hashes and package_inventory(root,package_state)==package_state,'terminal SDK/helper/package custody')
    for arm in arms:final_arm(arm)
    check({p.name for p in out.iterdir()}=={'sdk.json'}|{r['role']+'-'+r['tfm']+s for r in arms for s in ('.json','.trx')},'exact flat evidence census before judge')
    judge_record,judge_log=run('judge',['/usr/bin/python3','-I','-B',str(helper/'judge.py'),str(out)],root,deadline=120,active_required=False)
    judge_bytes=raw(judge_log)
    check(len(judge_bytes)<1024**2 and judge_bytes.startswith(b'SA102_FOCUSED_RESULT_PASS ') and judge_bytes.count(b'\n')==1,'strict independent result judge')
    for arm in arms:final_arm(arm)
    check(package_inventory(root,package_state)==package_state and sdk_inventory()==sdk_receipt['sdkFiles'] and {n:digest(helper/n) for n in helper_hashes}==helper_hashes and doc(out/'sdk.json')==sdk_receipt and doc(work/'sa102-owner.json',owner_sha)==owner and git(root,'rev-parse','HEAD')==ghsha and git(root,'rev-parse','HEAD^{tree}')==helper_tree and not git(root,'status','--porcelain','--untracked-files=all'),'final custody after independent judge')
    write(out/'terminal.json',{'status':'PASS','managedOnly':True,'base':BASE,'baseTree':BASE_TREE,'helperCommit':ghsha,'helperTree':helper_tree,'manifestSHA256':MANIFEST_SHA,'casesSHA256':CASES_SHA,'controllerSHA256':helper_hashes['compare.py'],'judgeSourceSHA256':helper_hashes['judge.py'],'sdk':SDKVER,'runtime':RUNTIME,'arms':{r['role']+'-'+r['tfm']:digest(out/(r['role']+'-'+r['tfm']+'.json')) for r in arms},'judgeSHA256':sha(judge_bytes),'judgeProcessReceipt':digest(rawdir/'judge/terminal.json'),'judgeProcess':judge_record,'ownerSHA256':owner_sha,'canonicalCompileRoot':str(work/'compile'),'archivedArms':6,'packageState':package_state,'resource':resources()})
    print(judge_bytes.decode().strip(),flush=True)
if __name__=='__main__':
    try:main()
    except BaseException as e:
        try:
            if globals().get('stage_owned') and out.is_dir() and not out.is_symlink() and out.resolve()==out:
                write(out/'HOLD.json',{'status':'HOLD','errorType':type(e).__name__,'noRetry':True,**({'imageFailure':image_failure_details} if 'image_failure_details' in globals() else {})})
        except BaseException:pass
        print('SA102_MANAGED_COMPARISON_HOLD',type(e).__name__,str(e)[:600],flush=True)
        raise SystemExit(1)
