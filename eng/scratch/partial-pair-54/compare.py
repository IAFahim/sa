"""Guarded cancellation-only differential on the same accepted SA source."""
from pathlib import Path
import os,json,hashlib,subprocess as sp,sys,itertools,xml.etree.ElementTree as ET
def check(ok,msg):
    if not ok:raise RuntimeError(msg)
def sha(data):return hashlib.sha256(data).hexdigest()
def digest(file):
    check(file.is_file() and not file.is_symlink(),file.name)
    return sha(file.read_bytes())
def git(*args):return sp.check_output(['git',*args],text=True).strip()
base='d456f4da54c435f6959d3eb37a80d7f440fa92c3'
trees={"owner":"f17e941ef8d7b0e9963fd8004a86f652e6b4366d","erased":"7d4d47c0f25cc9ef7578baf9837ff7a21cd216da","paired":"758998b9191d18585004ebe7a50d90f30974ab09","exact":"6b6dba222cc32033152ec19f8be1e7e643683724"}
mixed={'SA.Animation.Tests.WideMotionWarpPartialPairDirectionTests.AdvancingWideWarpDoesNotDistortAnAlreadyRoundedMixedPairDirection(negative: '+str(neg)+')':neg for neg in [False,True]}
old=set(["SA.Animation.Tests.WideMotionWarpCancellationTests.AdvancingWideWarpPreservesCapHeadroomBoundary(negative: False, atMax: False, subnormal: False)","SA.Animation.Tests.WideMotionWarpCancellationTests.AdvancingWideWarpPreservesCapHeadroomBoundary(negative: True, atMax: False, subnormal: False)","SA.Animation.Tests.WideMotionWarpCancellationTests.AdvancingWideWarpRecoversOnlyFeasibleSaturatedDirection(negative: False, inward: True)","SA.Animation.Tests.WideMotionWarpCancellationTests.AdvancingWideWarpRecoversOnlyFeasibleSaturatedDirection(negative: True, inward: True)","SA.Animation.Tests.WideMotionWarpCancellationTests.AdvancingWideWarpRetainsCancellationDirection(targetMatchesRoot: False, negative: False, preserveVertical: False, adjacent: False)","SA.Animation.Tests.WideMotionWarpCancellationTests.AdvancingWideWarpRetainsCancellationDirection(targetMatchesRoot: False, negative: False, preserveVertical: True, adjacent: False)","SA.Animation.Tests.WideMotionWarpCancellationTests.AdvancingWideWarpRetainsCancellationDirection(targetMatchesRoot: False, negative: True, preserveVertical: False, adjacent: False)","SA.Animation.Tests.WideMotionWarpCancellationTests.AdvancingWideWarpRetainsCancellationDirection(targetMatchesRoot: False, negative: True, preserveVertical: True, adjacent: False)","SA.Animation.Tests.WideMotionWarpCancellationTests.AdvancingWideWarpRetainsCancellationDirection(targetMatchesRoot: True, negative: False, preserveVertical: False, adjacent: False)","SA.Animation.Tests.WideMotionWarpCancellationTests.AdvancingWideWarpRetainsCancellationDirection(targetMatchesRoot: True, negative: False, preserveVertical: True, adjacent: False)","SA.Animation.Tests.WideMotionWarpCancellationTests.AdvancingWideWarpRetainsCancellationDirection(targetMatchesRoot: True, negative: True, preserveVertical: False, adjacent: False)","SA.Animation.Tests.WideMotionWarpCancellationTests.AdvancingWideWarpRetainsCancellationDirection(targetMatchesRoot: True, negative: True, preserveVertical: True, adjacent: False)"])
messages={"SA.Animation.Tests.WideMotionWarpCancellationTests.AdvancingWideWarpRetainsCancellationDirection(targetMatchesRoot: True, negative: True, preserveVertical: False, adjacent: False)":"Assert.Equal() Failure: Values differ\nExpected: -8\nActual:   -10","SA.Animation.Tests.WideMotionWarpCancellationTests.AdvancingWideWarpRetainsCancellationDirection(targetMatchesRoot: False, negative: False, preserveVertical: False, adjacent: False)":"Assert.Equal() Failure: Values differ\nExpected: 8\nActual:   10","SA.Animation.Tests.WideMotionWarpCancellationTests.AdvancingWideWarpRetainsCancellationDirection(targetMatchesRoot: False, negative: True, preserveVertical: True, adjacent: False)":"Assert.Equal() Failure: Values differ\nExpected: -8\nActual:   -10","SA.Animation.Tests.WideMotionWarpCancellationTests.AdvancingWideWarpRecoversOnlyFeasibleSaturatedDirection(negative: False, inward: True)":"Assert.Equal() Failure: Values differ\nExpected: 8\nActual:   10","SA.Animation.Tests.WideMotionWarpCancellationTests.AdvancingWideWarpPreservesCapHeadroomBoundary(negative: False, atMax: False, subnormal: False)":"Assert.Equal() Failure: Values differ\nExpected: 1090519040\nActual:   1092616192","SA.Animation.Tests.WideMotionWarpCancellationTests.AdvancingWideWarpRetainsCancellationDirection(targetMatchesRoot: True, negative: False, preserveVertical: True, adjacent: False)":"Assert.Equal() Failure: Values differ\nExpected: 8\nActual:   10","SA.Animation.Tests.WideMotionWarpCancellationTests.AdvancingWideWarpRetainsCancellationDirection(targetMatchesRoot: True, negative: True, preserveVertical: True, adjacent: False)":"Assert.Equal() Failure: Values differ\nExpected: -8\nActual:   -10","SA.Animation.Tests.WideMotionWarpCancellationTests.AdvancingWideWarpPreservesCapHeadroomBoundary(negative: True, atMax: False, subnormal: False)":"Assert.Equal() Failure: Values differ\nExpected: -1056964608\nActual:   -1054867456","SA.Animation.Tests.WideMotionWarpCancellationTests.AdvancingWideWarpRetainsCancellationDirection(targetMatchesRoot: False, negative: True, preserveVertical: False, adjacent: False)":"Assert.Equal() Failure: Values differ\nExpected: -8\nActual:   -10","SA.Animation.Tests.WideMotionWarpCancellationTests.AdvancingWideWarpRetainsCancellationDirection(targetMatchesRoot: True, negative: False, preserveVertical: False, adjacent: False)":"Assert.Equal() Failure: Values differ\nExpected: 8\nActual:   10","SA.Animation.Tests.WideMotionWarpCancellationTests.AdvancingWideWarpRecoversOnlyFeasibleSaturatedDirection(negative: True, inward: True)":"Assert.Equal() Failure: Values differ\nExpected: -8\nActual:   -10","SA.Animation.Tests.WideMotionWarpCancellationTests.AdvancingWideWarpRetainsCancellationDirection(targetMatchesRoot: False, negative: False, preserveVertical: True, adjacent: False)":"Assert.Equal() Failure: Values differ\nExpected: 8\nActual:   10"}
known=["SA.Animation.Tests.WideMotionWarpCancellationTests.AdvancingWideWarpRetainsCancellationDirection(targetMatchesRoot: False, negative: True, preserveVertical: True, adjacent: True)","SA.Animation.Tests.WideMotionWarpCancellationTests.AdvancingWideWarpPreservesCapHeadroomBoundary(negative: True, atMax: False, subnormal: True)","SA.Animation.Tests.WideMotionWarpCancellationTests.AdvancingWideWarpRecoversOnlyFeasibleSaturatedDirection(negative: True, inward: False)","SA.Animation.Tests.WideMotionWarpCancellationTests.AdvancingWideWarpKeepsLegacyWhenStoredCapIsUncertain(negative: True, rootOffset: 0, zIndex: 1)","SA.Animation.Tests.WideMotionWarpCancellationTests.AdvancingWideWarpKeepsLegacyWhenStoredCapIsUncertain(negative: False, rootOffset: 1, zIndex: 3)","SA.Animation.Tests.WideMotionWarpCancellationTests.AdvancingWideWarpKeepsLegacyWhenStoredCapIsUncertain(negative: False, rootOffset: -1, zIndex: 1)","SA.Animation.Tests.WideMotionWarpCancellationTests.AdvancingWideWarpPreservesCapHeadroomBoundary(negative: True, atMax: False, subnormal: False)","SA.Animation.Tests.WideMotionWarpCancellationTests.AdvancingWideWarpRetainsCancellationDirection(targetMatchesRoot: True, negative: True, preserveVertical: False, adjacent: False)","SA.Animation.Tests.WideMotionWarpCancellationTests.AdvancingWideWarpPreservesLegacySubnormalCases(negative: True, subnormalOutput: False)","SA.Animation.Tests.WideMotionWarpCancellationTests.AdvancingWideWarpKeepsLegacyWhenStoredCapIsUncertain(negative: True, rootOffset: 0, zIndex: 3)","SA.Animation.Tests.WideMotionWarpCancellationTests.AdvancingWideWarpKeepsLegacyWhenStoredCapIsUncertain(negative: False, rootOffset: 0, zIndex: 0)","SA.Animation.Tests.WideMotionWarpCancellationTests.AdvancingWideWarpKeepsLegacyWhenStoredCapIsUncertain(negative: False, rootOffset: 1, zIndex: 1)","SA.Animation.Tests.WideMotionWarpCancellationTests.AdvancingWideWarpRetainsCancellationDirection(targetMatchesRoot: False, negative: False, preserveVertical: True, adjacent: False)","SA.Animation.Tests.WideMotionWarpCancellationTests.AdvancingWideWarpPreservesLegacySubnormalCases(negative: True, subnormalOutput: True)","SA.Animation.Tests.WideMotionWarpCancellationTests.AdvancingWideWarpPreservesCapHeadroomBoundary(negative: False, atMax: False, subnormal: False)","SA.Animation.Tests.WideMotionWarpCancellationTests.AdvancingWideWarpKeepsLegacyWhenStoredCapIsUncertain(negative: False, rootOffset: 1, zIndex: 2)","SA.Animation.Tests.WideMotionWarpCancellationTests.AdvancingWideWarpRetainsCancellationDirection(targetMatchesRoot: True, negative: False, preserveVertical: False, adjacent: False)","SA.Animation.Tests.WideMotionWarpCancellationTests.AdvancingWideWarpRetainsCancellationDirection(targetMatchesRoot: False, negative: False, preserveVertical: False, adjacent: False)","SA.Animation.Tests.WideMotionWarpCancellationTests.AdvancingWideWarpPreservesRecoveryAtSaturatedRoot(negative: False, uncapped: True)","SA.Animation.Tests.WideMotionWarpCancellationTests.AdvancingWideWarpKeepsLegacyWhenStoredCapIsUncertain(negative: False, rootOffset: 1, zIndex: 0)","SA.Animation.Tests.WideMotionWarpCancellationTests.AdvancingWideWarpKeepsLegacyWhenStoredCapIsUncertain(negative: True, rootOffset: 0, zIndex: 0)","SA.Animation.Tests.WideMotionWarpCancellationTests.AdvancingWideWarpPreservesCapHeadroomBoundary(negative: False, atMax: True, subnormal: True)","SA.Animation.Tests.WideMotionWarpCancellationTests.AdvancingWideWarpPreservesCapHeadroomBoundary(negative: True, atMax: True, subnormal: True)","SA.Animation.Tests.WideMotionWarpCancellationTests.AdvancingWideWarpPreservesCapHeadroomBoundary(negative: True, atMax: True, subnormal: False)","SA.Animation.Tests.WideMotionWarpCancellationTests.AdvancingWideWarpPreservesLegacySubnormalCases(negative: False, subnormalOutput: False)","SA.Animation.Tests.WideMotionWarpCancellationTests.AdvancingWideWarpRetainsCancellationDirection(targetMatchesRoot: True, negative: True, preserveVertical: True, adjacent: True)","SA.Animation.Tests.WideMotionWarpCancellationTests.AdvancingWideWarpRecoversOnlyFeasibleSaturatedDirection(negative: True, inward: True)","SA.Animation.Tests.WideMotionWarpCancellationTests.AdvancingWideWarpKeepsLegacyWhenStoredCapIsUncertain(negative: True, rootOffset: 1, zIndex: 0)","SA.Animation.Tests.WideMotionWarpCancellationTests.AdvancingWideWarpKeepsLegacyWhenStoredCapIsUncertain(negative: False, rootOffset: 0, zIndex: 3)","SA.Animation.Tests.WideMotionWarpCancellationTests.AdvancingWideWarpRetainsCancellationDirection(targetMatchesRoot: False, negative: True, preserveVertical: False, adjacent: False)","SA.Animation.Tests.WideMotionWarpCancellationTests.AdvancingWideWarpRetainsCancellationDirection(targetMatchesRoot: True, negative: False, preserveVertical: True, adjacent: False)","SA.Animation.Tests.WideMotionWarpCancellationTests.AdvancingWideWarpRecoversOnlyFeasibleSaturatedDirection(negative: False, inward: False)","SA.Animation.Tests.WideMotionWarpCancellationTests.AdvancingWideWarpPreservesLegacySubnormalCases(negative: False, subnormalOutput: True)","SA.Animation.Tests.WideMotionWarpCancellationTests.AdvancingWideWarpRetainsCancellationDirection(targetMatchesRoot: False, negative: True, preserveVertical: True, adjacent: False)","SA.Animation.Tests.WideMotionWarpCancellationTests.AdvancingWideWarpKeepsLegacyWhenStoredCapIsUncertain(negative: True, rootOffset: 1, zIndex: 3)","SA.Animation.Tests.WideMotionWarpCancellationTests.AdvancingWideWarpRetainsCancellationDirection(targetMatchesRoot: False, negative: True, preserveVertical: False, adjacent: True)","SA.Animation.Tests.WideMotionWarpCancellationTests.AdvancingWideWarpRecoversOnlyFeasibleSaturatedDirection(negative: False, inward: True)","SA.Animation.Tests.WideMotionWarpCancellationTests.AdvancingWideWarpPreservesRecoveryAtSaturatedRoot(negative: True, uncapped: False)","SA.Animation.Tests.WideMotionWarpCancellationTests.AdvancingWideWarpPreservesCapHeadroomBoundary(negative: False, atMax: True, subnormal: False)","SA.Animation.Tests.WideMotionWarpCancellationTests.AdvancingWideWarpKeepsLegacyWhenStoredCapIsUncertain(negative: False, rootOffset: 0, zIndex: 2)","SA.Animation.Tests.WideMotionWarpCancellationTests.AdvancingWideWarpPreservesCapHeadroomBoundary(negative: False, atMax: False, subnormal: True)","SA.Animation.Tests.WideMotionWarpCancellationTests.AdvancingWideWarpPreservesRecoveryAtSaturatedRoot(negative: False, uncapped: False)","SA.Animation.Tests.WideMotionWarpCancellationTests.AdvancingWideWarpRetainsCancellationDirection(targetMatchesRoot: True, negative: False, preserveVertical: True, adjacent: True)","SA.Animation.Tests.WideMotionWarpCancellationTests.AdvancingWideWarpKeepsLegacyWhenStoredCapIsUncertain(negative: True, rootOffset: 1, zIndex: 1)","SA.Animation.Tests.WideMotionWarpCancellationTests.AdvancingWideWarpRetainsCancellationDirection(targetMatchesRoot: True, negative: True, preserveVertical: True, adjacent: False)","SA.Animation.Tests.WideMotionWarpCancellationTests.AdvancingWideWarpKeepsLegacyWhenStoredCapIsUncertain(negative: False, rootOffset: -1, zIndex: 3)","SA.Animation.Tests.WideMotionWarpCancellationTests.AdvancingWideWarpKeepsLegacyWhenStoredCapIsUncertain(negative: True, rootOffset: -1, zIndex: 2)","SA.Animation.Tests.WideMotionWarpCancellationTests.AdvancingWideWarpPreservesLegacyWithoutFinitePredictionHeadroom(negative: False)","SA.Animation.Tests.WideMotionWarpCancellationTests.AdvancingWideWarpKeepsLegacyWhenStoredCapIsUncertain(negative: False, rootOffset: -1, zIndex: 2)","SA.Animation.Tests.WideMotionWarpCancellationTests.AdvancingWideWarpKeepsLegacyWhenStoredCapIsUncertain(negative: True, rootOffset: -1, zIndex: 0)","SA.Animation.Tests.WideMotionWarpCancellationTests.AdvancingWideWarpRetainsCancellationDirection(targetMatchesRoot: False, negative: False, preserveVertical: False, adjacent: True)","SA.Animation.Tests.WideMotionWarpCancellationTests.AdvancingWideWarpKeepsLegacyWhenStoredCapIsUncertain(negative: True, rootOffset: -1, zIndex: 3)","SA.Animation.Tests.WideMotionWarpCancellationTests.AdvancingWideWarpKeepsLegacyWhenStoredCapIsUncertain(negative: True, rootOffset: -1, zIndex: 1)","SA.Animation.Tests.WideMotionWarpCancellationTests.AdvancingWideWarpRetainsCancellationDirection(targetMatchesRoot: True, negative: True, preserveVertical: False, adjacent: True)","SA.Animation.Tests.WideMotionWarpCancellationTests.AdvancingWideWarpKeepsLegacyWhenStoredCapIsUncertain(negative: True, rootOffset: 1, zIndex: 2)","SA.Animation.Tests.WideMotionWarpCancellationTests.AdvancingWideWarpKeepsLegacyWhenStoredCapIsUncertain(negative: False, rootOffset: 0, zIndex: 1)","SA.Animation.Tests.WideMotionWarpCancellationTests.AdvancingWideWarpRetainsCancellationDirection(targetMatchesRoot: True, negative: False, preserveVertical: False, adjacent: True)","SA.Animation.Tests.WideMotionWarpCancellationTests.AdvancingWideWarpRetainsCancellationDirection(targetMatchesRoot: False, negative: False, preserveVertical: True, adjacent: True)","SA.Animation.Tests.WideMotionWarpCancellationTests.AdvancingWideWarpPreservesRecoveryAtSaturatedRoot(negative: True, uncapped: True)","SA.Animation.Tests.WideMotionWarpCancellationTests.AdvancingWideWarpKeepsLegacyWhenStoredCapIsUncertain(negative: False, rootOffset: -1, zIndex: 0)","SA.Animation.Tests.WideMotionWarpCancellationTests.AdvancingWideWarpKeepsLegacyWhenStoredCapIsUncertain(negative: True, rootOffset: 0, zIndex: 2)","SA.Animation.Tests.WideMotionWarpCancellationTests.AdvancingWideWarpPreservesLegacyWithoutFinitePredictionHeadroom(negative: True)"]
new={}
for a,b,c,d in itertools.product([False,True],repeat=4):
    name=f'SA.Animation.Tests.WideMotionWarpPartialPairTests.AdvancingWideWarpKeepsTheExactPairedDirection(targetEqualsRoot: {a}, negative: {b}, threeAxes: {c}, aligned: {d})'
    new[name]=(b,c,d)
partial={n for n,(_,_,d) in new.items() if not d}
check(len(partial)==8 and len(old)==12,'test oracles')
root=Path.cwd().resolve()
helper=root/'eng/scratch/partial-pair-54'
out=Path(os.environ['RUNNER_TEMP'])/'sa54-proof'
temp=out.parent
check(temp.is_absolute() and temp.resolve()==temp and root.resolve()==root and not out.is_symlink(),'not canonical')
out.mkdir()
feed=temp/'sa54-packages'
feed.mkdir()
os.environ['NUGET_PACKAGES']=str(feed)
check(root.stat().st_dev==temp.stat().st_dev,'different volumes')
check(git('show','-s','--format=%P','HEAD')==base,'wrong parent')
dot=Path(os.environ['DOTNET_ROOT'])/'dotnet'
def run(*args):
    print('running',*args,flush=True)
    return sp.run(args,check=True)
def product_hashes(tfm,folder):
    hashes={}
    for name in ['SA.Animation','SA.Motion','SA.Shape','SA.Animation.Content']:
        f=Path('src')/name/'bin'/'Release'/tfm/(name+'.dll')
        check(digest(f)==digest(folder/f.name),'wrong product '+name)
        stamps={'net10.0':b'.NETCoreApp,Version=v10.0','netstandard2.1':b'.NETStandard,Version=v2.1'}
        image=f.read_bytes()
        check([k for k,v in stamps.items() if v in image]==[tfm],'assembly framework stamp '+name)
        check(digest(f.with_suffix('.pdb'))==digest((folder/f.name).with_suffix('.pdb')),'product symbols '+name)
        hashes[name]=digest(f)
    manifest=json.loads((folder/'SA.Animation.Tests.deps.json').read_bytes())
    rt=manifest['runtimeTarget']['name']
    check(rt=='.NETCoreApp,Version=v10.0','wrong test runtime')
    libs={k.split('/')[0]:v.get('runtime',{}) for k,v in manifest['targets'][rt].items() if k.startswith('SA.')}
    check(set(libs)==set(hashes)|{'SA.Animation.Tests'} and all(set(v)=={n+'.dll'} for n,v in libs.items()),'unexpected runtime dependency')
    return hashes
def graphs():
    rows={}
    for module in ['SA.Animation','SA.Motion','SA.Shape','SA.Animation.Content','SA.Animation.Tests']:
        project=Path('tests' if module.endswith('.Tests') else 'src')/module
        assets=json.loads((project/'obj/project.assets.json').read_bytes())
        expected={'net10.0'} if module.endswith('.Tests') else ({'netstandard2.1', 'net10.0'} if tfm=='net10.0' else {'netstandard2.1'})
        frameworks=assets['project']['frameworks']
        check(set(assets['targets'])==expected and set(frameworks)==expected,'assets TFM '+module)
        graph={k:assets[k] for k in ['targets','libraries','projectFileDependencyGroups']}
        restore=assets['project']['restore']
        check(restore.get('restoreLockProperties',{}).get('restoreLockedMode') is True,'unlocked graph')
        check(Path(restore['projectPath']).resolve()==(project/(module+'.csproj')).resolve(),'project mismatch')
        check(Path(restore['packagesPath']).resolve()==feed and {Path(k).resolve() for k in assets['packageFolders']}=={feed},'unexpected package root')
        check(set(restore['sources'])=={'https://api.nuget.org/v3/index.json'},'unexpected NuGet source')
        archives={}
        locked=json.loads((folder/'packages.lock.json').read_bytes())['dependencies']['net10.0']
        locked={key.lower():val for key,val in locked.items()}
        for ident,entry in assets['libraries'].items():
            if entry['type']!='package':continue
            dest=feed/entry['path']
            archive=dest/((ident.replace('/','.')).lower()+'.nupkg')
            check(archive.resolve().is_relative_to(feed) and archive.is_file() and not archive.is_symlink(),'package missing')
            with archive.open('rb') as stream:
                code=hashlib.file_digest(stream,'sha512').digest()
            archives[ident]=code.hex()
            if module.endswith('.Tests'):
                key,version=ident.lower().split('/')
                check(locked[key]['contentHash']==entry['sha512'] and locked[key]['resolved'].lower()==version,'content not in lock')
        graph['archives']=archives
        graph['restore']={k:restore.get(k) for k in ('packagesPath','sources','configFilePaths','restoreLockProperties','restoreAuditProperties')}
        if module.endswith('.Tests'):
            stamp='.NETCoreApp,Version=v10.0' if tfm=='net10.0' else '.NETStandard,Version=v2.1'
            refs=[o.get('framework') for o in assets['targets']['net10.0'].values() if o.get('type')=='project']
            check(refs==[stamp]*4,'incorrect linked library framework')
        graph['downloads']={k:v.get('downloadDependencies',[]) for k,v in frameworks.items()}
        rows[module]=sha(json.dumps(graph,sort_keys=True).encode())
    return rows
seen_ids=set()
def verify_trx(path,code,role,expected_host):
    b=path.read_bytes()
    check(0<len(b)<5000000 and b'<!DOCTYPE' not in b,'TRX')
    e=ET.fromstring(b)
    ns='{http://microsoft.com/schemas/VisualStudio/TeamTest/2010}'
    check(e.tag==ns+'TestRun' and all(v.tag.startswith(ns) for v in e.iter()),'TRX namespace')
    check(sorted(v.tag for v in e)==sorted(ns+s for s in 'Times TestSettings Results TestDefinitions TestEntries TestLists ResultSummary'.split()),'TRX sections')
    results=e.findall('./{*}Results/{*}UnitTestResult')
    counts=e.find('./{*}ResultSummary/{*}Counters')
    ids={r.get('testName'):r.get('testId') for r in results}
    check(len(ids)==len(results)==len(set(ids.values()))==80,'duplicate or missing results')
    check(set(new)<=set(ids) and old<=set(ids),'missing expected identities')
    check(all(r.get('outcome') in ('Passed','Failed') for r in results),'unexpected skip')
    failed={r.get('testName') for r in results if r.get('outcome')=='Failed'}
    expected={'owner':old|partial,'erased':partial,'paired':set(mixed),'exact':set()}[role]
    check(failed==expected,repr(failed^expected))
    check(code==int(bool(expected)),'unexpected test process result')
    import re,uuid
    check(set(ids)==set(new)|set(known)|set(mixed),'unrecognized fixture row')
    def guid(x):
        check(uuid.UUID(x).int!=0 and str(uuid.UUID(x))==x,'noncanonical guid')
        return x
    guid(e.get('id'))
    runs={guid(q.get('testId')):guid(q.get('executionId')) for q in results}
    runids={e.get('id'),*runs.values()}
    check(len(runids)==81 and seen_ids.isdisjoint(runids),'not a fresh run')
    seen_ids.update(runids)
    entries=e.findall('./{*}TestEntries/{*}TestEntry')
    defs=e.findall('./{*}TestDefinitions/{*}UnitTest')
    check(len(entries)==len(defs)==len(set(runs.values()))==len(results),'entries')
    check(runs=={q.get('testId'):q.get('executionId') for q in entries},'wrong run IDs')
    check(runs=={q.get('id'):q.find('./{*}Execution').get('id') for q in defs},'wrong definitions')
    for q in defs:
        m=q.find('./{*}TestMethod')
        check(m.get('adapterTypeName')=='executor://xunit/VsTestRunner3/netcore/','adapter')
        loaded=m.get('codeBase').replace('\\','/')
        check(q.get('storage').replace('\\','/')==loaded.lower() and loaded==str(expected_host.resolve()/'SA.Animation.Tests.dll'),'wrong assembly')
        name=q.get('name')
        check(ids[name]==q.get('id') and name.split('(')[0]==m.get('className')+'.'+m.get('name'),'test definition mismatch')
    summary=e.find('./{*}ResultSummary')
    check(summary.get('outcome')==('Failed' if expected else 'Completed'),'unexpected suite status')
    check([v.tag for v in summary]==[ns+'Counters',ns+'Output']+([ns+'RunInfos'] if expected else []),'summary shape')
    output=summary.find('./{*}Output')
    check([v.tag for v in output]==[ns+'StdOut'],'unrecognized summary output')
    stdout=output.findtext('./{*}StdOut','')
    check(re.match(r'^\[xUnit\.net [0-9:.]+\] xUnit\.net VSTest Adapter v3\.1\.5\+1b188a7b0a \(64-bit \.NET 10\.0\.16\)',stdout),'adapter/runtime version')
    check('Finished:    SA.Animation.Tests' in stdout,'unfinished suite')
    zero='error timeout aborted inconclusive passedButRunAborted notRunnable notExecuted disconnected warning completed inProgress pending'.split()
    check(set(counts.attrib)==set(zero)|{'total','executed','passed','failed'} and all(counts.get(k)=='0' for k in zero),'invalid counters')
    info=summary.findall('./{*}RunInfos/{*}RunInfo')
    check(len(info)==len(expected) and all(q.get('outcome')=='Error' for q in info),'additional errors')
    lines=[re.fullmatch(r'\[xUnit\.net [0-9:.]+\]\s+(.+) \[FAIL\]',q.findtext('./{*}Text','')) for q in info]
    check(all(lines) and {m.group(1) for m in lines}==expected,'unexpected xUnit markers')
    for k,n in dict(total=80,executed=80,passed=80-len(expected),failed=len(expected)).items():
        check(int(counts.get(k))==n,k)
    for r in results:
        name=r.get('testName')
        if name not in failed:
            check(r.find('./{*}Output/{*}ErrorInfo') is None,'error on passing test')
            continue
        msg=r.findtext('./{*}Output/{*}ErrorInfo/{*}Message','')
        check('Assert.' in msg,'not an expected assertion: '+msg[:140])
        stack=r.findtext('./{*}Output/{*}ErrorInfo/{*}StackTrace','')
        line=66 if name in mixed else 63 if name in partial else 185 if 'Headroom' in name else 141 if 'Saturated' in name else 60 if 'preserveVertical: True' in name else 59
        file=name.split('(')[0].split('.')[-2]+'.cs'
        firstline=stack.splitlines()[0].strip()
        check(firstline.startswith('at '+name.split('(')[0]+'(') and firstline.endswith('/tests/SA.Animation.Tests/'+file+':line '+str(line)),'failure location')
        if name in mixed:check(msg.split()==['Assert.Equal()', 'Failure:', 'Values', 'differ','Expected:',str(0x3f35124a | (int(mixed[name])<<31)),'Actual:',str(0x3f35124b | (int(mixed[name])<<31))],'wrong mixed failure')
        if name in old:check(msg.strip()==messages[name].strip(),'different historical cause '+msg[:180])
        if name in partial:
            negative,three,_=new[name]
            actual,wanted=(0x407adb81,0x40800000) if three else (0x40e24630,0x41000000)
            if negative:actual-=2**31;wanted-=2**31
            check(msg.split()==['Assert.Equal()', 'Failure:', 'Values', 'differ','Expected:',str(wanted),'Actual:',str(actual)],'not the asserted cancellation mismatch: '+msg[:180])
    return ids,sorted(failed)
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
            r["dllIdentityFields"]=ps;r["pdbIdentityFields"]=pdsp[0]
            r["differingBytes"]=[sum(m!=q for m,q in zip(x[k],y[k])) for k in ("dll","pdb")]
        report[n]=r
    return report

def seal(folder):
    check(not any(f.is_symlink() for f in folder.rglob('*')),'unexpected host link')
    return {f.relative_to(folder).as_posix():digest(f) for f in folder.rglob('*') if f.is_file()}
def compare_common(previous,current):
    allowed={'SA.Animation.dll','SA.Animation.pdb'}
    check(previous.keys()==current.keys() and {p for p in current if current[p]!=previous[p]}==allowed,'common host changes')
def make_common(source,changed,receipt,label):
    import shutil
    combined=Path(os.environ['RUNNER_TEMP'])/('common-'+label)/'tests/SA.Animation.Tests/bin/Release/net10.0'
    check(seal(source)==receipt,'reference host drift')
    fresh=combined.parents[4]
    check(fresh.parent==temp and fresh.parent==fresh.parent.resolve() and not fresh.exists() and not fresh.is_symlink(),'not fresh')
    fresh.mkdir()
    combined.mkdir(parents=True)
    for fname in receipt:
        item=combined/fname
        item.parent.mkdir(exist_ok=True,parents=True)
        origin=changed if fname in ['SA.Animation.dll','SA.Animation.pdb'] else source
        with (origin/fname).open('rb') as fi, item.open('xb') as fo:shutil.copyfileobj(fi,fo)
    copied=seal(combined)
    compare_common(receipt,copied)
    check(all(copied[n]==digest(changed/n) for n in ['SA.Animation.dll','SA.Animation.pdb']),'frozen product mismatch')
    return combined
all_ids=None
run_filter='FullyQualifiedName~WideMotionWarpCancellationTests|FullyQualifiedName~WideMotionWarpPartialPairTests|FullyQualifiedName~WideMotionWarpPartialPairDirectionTests'
run_number=0
run_select=0
print('DOTNET',sp.check_output([dot,'--list-runtimes'],text=True),flush=True)
for tfm in ['net10.0','netstandard2.1']:
    products=set()
    common=None
    for role,tree in trees.items():
        os.chdir(root)
        name=role+'-'+tfm
        path=Path(os.environ['RUNNER_TEMP'])/'sa54-compile'
        archived=Path(os.environ['RUNNER_TEMP'])/('sa54-'+name)
        check(not archived.exists() and not archived.is_symlink(),'archive conflict')
        check(not path.exists() and not path.is_symlink(),'reused path')
        git('worktree','add','--detach',str(path),base)
        os.chdir(path)
        check(git('rev-parse','HEAD')==base and not git('status','--porcelain'),'wrong source')
        for label in ['common','mixed',role]:
            run('git','apply','--index','--whitespace=error',helper/(label+'.patch'))
        def exact():
            check(git('write-tree')==tree and not git('diff','--name-only') and not git('ls-files','--others','--exclude-standard'),'wrong comparison tree')
        exact()
        run('python3','-B','eng/sync_unity.py','--check')
        check(sp.check_output([dot,'--version'],text=True).strip()=='10.0.405','SDK')
        folder=Path('tests/SA.Animation.Tests')
        project=folder/'SA.Animation.Tests.csproj'
        check((folder/'packages.lock.json').is_file(),'missing lock')
        opts=[] if tfm=='net10.0' else ['-p:SaLibraryFramework=netstandard2.1']

        run(dot,'restore',project,'--force','--locked-mode',*opts)
        run(dot,'build',project,'--no-restore','-c','Release','--disable-build-servers','-m:1','-p:UseSharedCompilation=false',*opts)
        exact()
        host=folder/'bin/Release/net10.0'
        selected=product_hashes(tfm,host)
        deps=graphs()
        snapshot=seal(host)
        other={k:v for k,v in snapshot.items() if k not in ['SA.Animation.dll','SA.Animation.pdb']}
        check('SA.Animation.dll' in snapshot and 'SA.Animation.pdb' in snapshot,'implementation')
        identity=None
        if common is None:
            common=deps; hostseal=other
            original=identity_inputs(host);first=host.resolve();firstseal=snapshot
        else:
            diff=sorted(key for key in set(other)|set(hostseal) if other.get(key)!=hostseal.get(key))
            if diff and tfm=='netstandard2.1':
                check(set(diff)<={s+e for s in ('SA.Shape','SA.Animation.Content','SA.Animation.Tests') for e in ('.dll','.pdb')},'nonproject host drift')
                identity=identity_pair_bytes(original,identity_inputs(host))
                print('INDEPENDENT_BUILD_IDENTITY_DIAGNOSTIC',json.dumps(identity),flush=True)
            else:check(not diff,'unexpected host output drift: '+str(diff))
        check(deps==common,'dependency graph changed')
        products.add(selected['SA.Animation'])
        assembly=digest(host/'SA.Animation.Tests.dll')
        report=out/(name+'.trx')
        rc=sp.run([dot,'test',project,'-c','Release','--no-build','--no-restore',*opts,'--results-directory',out,'--logger','trx;LogFileName='+report.name,'--filter','FullyQualifiedName~WideMotionWarpCancellationTests|FullyQualifiedName~WideMotionWarpPartialPairTests|FullyQualifiedName~WideMotionWarpPartialPairDirectionTests']).returncode
        ids,failed=verify_trx(report,rc,role,host)
        if all_ids is None:all_ids=ids
        check(all_ids==ids,'discovery drift')
        exact()
        check(selected==product_hashes(tfm,host) and assembly==digest(host/'SA.Animation.Tests.dll'),'output changed')
        row=dict(name=name,tree=tree,tfm=tfm,exit=rc,passed=80-len(failed),expectedFailures=failed,products=selected,assembly=assembly,trx=digest(report),graphs=deps)
        check(snapshot==seal(host),'independent host drift')
        run_number+=1
        row['hostDigest']=sha(json.dumps(snapshot,sort_keys=True).encode())
        row['identityOnlyEvidence']=identity
        if tfm=='netstandard2.1' and role!='owner':
            combined=make_common(first,host,firstseal,name)
            frozen=seal(combined)
            path2=out/('common-'+name+'.trx')
            code2=sp.run([dot,'vstest',combined/'SA.Animation.Tests.dll','--TestAdapterPath:'+str(combined),'--TestCaseFilter:'+run_filter,'--Logger:trx;LogFileName='+path2.name,'--ResultsDirectory:'+str(out)]).returncode
            ids2,failed2=verify_trx(path2,code2,role,combined)
            check(frozen==seal(combined) and ids==ids2 and failed==failed2,'supplemental common-host mismatch')
            check(firstseal==seal(first) and snapshot==seal(host),'fresh output drift')
            row['commonHost']=dict(trx=digest(path2),exit=code2,hostDigest=sha(json.dumps(frozen,sort_keys=True).encode()),baseline=sha(json.dumps(firstseal,sort_keys=True).encode()))
            run_select+=1
        print('ARM',name,row['passed'],len(failed),flush=True)
        (out/(name+'.json')).write_text(json.dumps(row,sort_keys=True)+'\n')
        os.chdir(root)
        git('worktree','move',str(path),str(archived))
        retained=archived/host
        check(snapshot==seal(retained),'archive drift')
        if role=='owner':first=retained
    check(len(products)==4,'product not distinct')
check(run_number==8 and run_select==3,'missing arms')
print('PARTIAL_PAIR_COMPARISON_PASS: 60/80 -> 72/80 -> 78/80 -> 80/80 for each library; not Unity or timing')
