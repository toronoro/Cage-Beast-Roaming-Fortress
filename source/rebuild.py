"""Build Cage Beast Mobile into an empty output folder. Requires licensed local Meitou 0.26.2 win-x64 and .NET 11 SDK; no network."""
from pathlib import Path
import argparse,json,hashlib,sys,subprocess as sp,tempfile,shutil,contextlib
src=Path(__file__).resolve().parent
p=argparse.ArgumentParser()
p.add_argument('--work',type=Path,help='Keep compiler inputs in this new directory instead of using a private system temp folder.')
p.add_argument('--release',type=Path,required=True);p.add_argument('--sdk',type=Path,required=True);p.add_argument('--out',type=Path,required=True);p.add_argument('--code-only',action='store_true');q=p.parse_args();out=q.out.resolve();release=q.release.resolve();sdk=q.sdk.resolve();bin=sdk/'sdk/11.0.100';dotnet=sdk/'dotnet.exe';refs=sdk/'packs/Microsoft.NETCore.App.Ref/11.0.0/ref/net11.0';libs=[release/n for n in ('Meitou.Core.dll','Meitou.Data.dll','Meitou.Simulation.dll','MeitouClient.dll','0Harmony.dll')];assert out!=src and out!=release and not any(x.lower() in ('mods','save','saves') for x in out.parts) and (not out.exists() or not any(out.iterdir()));out.mkdir(exist_ok=True,parents=True)
for f in [dotnet,bin/'Roslyn/bincore/csc.dll',refs/'System.Runtime.dll',*libs]:
 if not f.is_file():raise SystemExit('Missing build dependency: '+str(f))
if q.work:
 work=q.work.resolve()
 if work.parent!=out.parent or work==out:raise SystemExit('--work must be a new sibling of --out')
 work.mkdir(exist_ok=False)
with (contextlib.nullcontext(work) if q.work else tempfile.TemporaryDirectory(dir=out.parent,prefix='cb-build-')) as w:
 tmp=Path(w)
 def compile(dst,files,target):
  args=['-nologo','-langversion:preview','-nullable:enable','-deterministic+','-optimize+','-target:'+target,'-out:"'+str(dst)+'"']+['-r:"'+str(f)+'"' for f in [*refs.glob('*.dll'),*libs]]+['"'+str(f)+'"' for f in files];rsp=tmp/(dst.stem+'.rsp');rsp.write_text('\n'.join(args),encoding='utf-8-sig');sp.run([dotnet,bin/'Roslyn/bincore/csc.dll','@'+str(rsp)],check=True)
 compile(out/'CageBeastMobile.dll',sorted((src/'src').glob('*.cs')),'library');tool=tmp/'RecordData.dll';compile(tool,[src/'tools/RecordData.cs'],'exe');sp.run([dotnet,'exec','--depsfile',release/'MeitouClient.deps.json','--runtimeconfig',bin/'dotnet.runtimeconfig.json','--additionalprobingpath',release,tool,'build',src/'data/records.json',out/'CageBeastRoamingFortress.mod'],check=True)
shutil.copyfile(src/'meitou.json',out/'meitou.json')
if not q.code_only: raise SystemExit('Use --code-only; use the game-ready art from the matching player ZIP.')
if (src/'runtime-sha256.json').exists():
 pins=json.loads((src/'runtime-sha256.json').read_bytes());pins={k:v for k,v in pins.items() if not q.code_only or '/' not in k};actual={f.relative_to(out).as_posix():hashlib.sha256(f.read_bytes()).hexdigest() for f in out.rglob('*') if f.is_file()};assert actual==pins,{'mismatch':[k for k in set(actual)|set(pins) if actual.get(k)!=pins.get(k)]}
print('Portable rebuild OK:',out)
