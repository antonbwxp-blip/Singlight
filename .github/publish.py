"""Promote a tested Windows artifact without running code from the build."""
import hashlib, html, json, os, re, subprocess, sys, time, zipfile
from pathlib import Path

repo = os.environ['GITHUB_REPOSITORY']
root = 'repos/' + repo + '/'
publish = sys.argv[1:] == ['--publish']
branch = 'testing/studio-2.20'
notes = os.getenv('NOTES', '').strip()
def check(ok, message):
    if not ok:
        raise SystemExit(message)

def gh(*args):
    return subprocess.check_output(['gh', *args]).decode()

def api(path):
    return json.loads(gh('api', root + path))

def post(path,data):
    return json.loads(subprocess.check_output(['gh','api',root+path,'--input','-'],input=json.dumps(data).encode()))

def digest(file):
    with open(file, 'rb') as stream:
        return 'sha256:' + hashlib.file_digest(stream, 'sha256').hexdigest()

rid = os.getenv('BUILD_ID')
pinned = publish and os.environ['GITHUB_EVENT_NAME']=='push'
automatic = os.environ['GITHUB_EVENT_NAME']=='workflow_run'
if automatic:
    trigger = json.loads(Path(os.environ['GITHUB_EVENT_PATH']).read_text())['workflow_run']
    rid = str(trigger['id'])
    request = trigger['head_commit']['message'].strip().split('\n',1)
    check(len(request)==2 and re.fullmatch(r'Ship Singlight [0-9]+\.[0-9]+\.[0-9]+', request[0]), 'Invalid release request')
    notes = request[1].strip()
if pinned:
    spec = json.loads(Path('.github/singlight-release.json').read_text())
    event = json.loads(Path(os.environ['GITHUB_EVENT_PATH']).read_text())
    check(event['head_commit']['message'].strip()=='Publish verified Singlight '+spec['version'], 'Release request mismatch')
    rid, notes = spec['run'], spec['notes'].strip()
if not rid:
    rid = str(next(x['id'] for x in api('actions/runs?status=success&branch=testing%2Fstudio-2.20&per_page=100')['workflow_runs'] if x['path']=='.github/workflows/studio-test.yml'))
check(rid.isdecimal(), 'Use the numeric Actions run ID')
run = api('actions/runs/' + rid)
check(run['path']=='.github/workflows/studio-test.yml' and run['event']=='push' and
      run['head_repository']['full_name']==repo and run['head_branch']==branch and
      run['conclusion']=='success', 'Expected a successful Singlight Windows build')
sha = run['head_sha']
assets = api('actions/runs/'+rid+'/artifacts')['artifacts']
pattern = r'Singlight-Studio-(\d+\.\d+\.\d+)-Windows-x64-Test'
asset, = [a for a in assets if re.fullmatch(pattern,a['name']) and not a['expired']]
version = re.fullmatch(pattern,asset['name'])[1]
if automatic:
    check(trigger['head_sha']==sha and request[0]=='Ship Singlight '+version, 'Wrong release commit or version')
    check(api('git/ref/heads/'+branch)['object']['sha']==sha, 'A newer build was pushed')
if pinned:
    check((version,sha,asset['digest'])==(spec['version'],spec['sha'],spec['digest']), 'Unexpected build')
tag = 'v'+version
prefix = 'Singlight-Studio-'+version
binary = Path(prefix+'-Windows-x64.zip')
web = Path(prefix+'-Web-Windows-x64.zip')
source = Path(prefix+'-Source.zip')
with binary.open('wb') as out:
    subprocess.run(['gh','api',root+'actions/artifacts/'+str(asset['id'])+'/zip'],stdout=out,check=True)
check(digest(binary)==asset['digest'], 'Artifact digest mismatch')
with zipfile.ZipFile(binary) as z, zipfile.ZipFile(source,'w',zipfile.ZIP_DEFLATED,compresslevel=6) as src:
    check(z.testzip() is None, 'Invalid ZIP')
    names = z.namelist()
    check(len(set(n.lower() for n in names))==len(names), 'Duplicate path')
    for n in names:
        check(re.fullmatch(r'SinglightStudio/[a-zA-Z0-9._/ -]+',n) and '..' not in n, 'Unexpected file path')
        if n.startswith(('SinglightStudio/Source/','SinglightStudio/licenses/')) or n in ('SinglightStudio/LICENSE.txt','SinglightStudio/START-HERE.txt'):
            src.writestr(zipfile.ZipInfo(n,(2020,1,1,0,0,0)),z.read(n),compress_type=zipfile.ZIP_DEFLATED)
    for item in ('SinglightStudio.exe','engine/Separate.exe','engine/lyrics.bin','engine/ffmpeg.exe','engine/instrumental.onnx','Source/Studio.rsp','Source/Build.ps1','Singlight-Test.cer'):
        check(z.getinfo('SinglightStudio/'+item).file_size>0,item)
    if tuple(map(int,version.split('.'))) >= (3,1,65):
        check(binary.stat().st_size <= 1073741824, 'Exceeds in-app update size')
        required = ['words.onnx','onnxruntime.dll']
        if tuple(map(int,version.split('.'))) < (3,1,108):
            required.append('words-he.onnx')
        else:
            check(not any(n.lower().endswith('/words-he.onnx') for n in names), 'Hebrew timing must be downloaded on demand')
        for name in required:
            check(z.getinfo('SinglightStudio/engine/'+name).file_size>0,'Missing '+name)
    guide = z.read('SinglightStudio/START-HERE.txt').decode('utf-8-sig')
    check(version+' TEST' in guide.splitlines()[0] and 'AssemblyVersion("'+version+'.0")' in z.read('SinglightStudio/Source/App.cs').decode('utf-8-sig'), 'Version mismatch')

page = Path('index.html').read_text()
old = re.search(r'"softwareVersion":"(\d+\.\d+\.\d+)"',page)[1]
check(tuple(map(int,version.split('.'))) >= tuple(map(int,old.split('.'))), 'Refusing a downgrade')
# Keep the original name for installed updaters and automated verification.
page = page.replace(old,version).replace(binary.name, web.name)
tutorial = re.sub(r'Windows · Singlight [0-9.]+','Windows · Singlight '+version,Path('tutorial.html').read_text())
check('Windows · Singlight '+version in tutorial, 'Missing tutorial version')
page = re.sub(r'Windows x64 · [\d.]+ MiB',f'Windows x64 · {binary.stat().st_size/1048576:.1f} MiB',page)
if notes:
    start = page.index('<section class="section" id="whats-new">')
    end = page.index('</section>',start)
    page = page[:start]+f'<section class="section" id="whats-new"><div class="kicker">New in {version}</div><h2>What’s new</h2><p class="lead">{html.escape(notes)}</p>'+page[end:]
guide = guide.replace('\r\n','\n').replace(version+' TEST',version,1)
guide = guide.replace('\n\n','\n\nSelf-signed Windows build. Windows may show an unknown publisher warning. The ZIP retains TEST labels.\n\n',1)
guide = re.sub(r'If you downloaded the Start EXE.*?For the ZIP, extract','Extract',guide,flags=re.S)
for file in (web,source):
    check(f'/releases/download/{tag}/{file}' in page,'Missing download link')
    print(file,digest(binary if file==web else file))
check('unknown publisher' in page and 'Self-signed' in page, 'Missing signing notice')
with open(os.environ['GITHUB_OUTPUT'],'a') as output:
    print('run='+rid,file=output)
if not publish:
    print('Dry run passed for',tag,sha)
    sys.exit(0)
check(notes and len(notes)<=1200 and (automatic or pinned or os.environ['GITHUB_EVENT_NAME']=='workflow_dispatch'), 'Enter a short release note')
check(api('branches/main')['commit']['sha']==os.environ['GITHUB_SHA'], 'Site changed. Rerun from main.')
existing = next((r for r in api('releases?per_page=100') if r['tag_name']==tag),None)
if not existing:
    check(tuple(map(int,version.split('.'))) > tuple(map(int,api('releases/latest')['tag_name'].lstrip('v').split('.'))), 'Refusing to replace a newer release')
    body = f'{notes}\n\nDownload **{binary}**, choose **Extract All**, then open SinglightStudio.exe. Keep the engine and DLLs together.\n\n**Signing notice** · Self-signed build with TEST labels. Windows may show an unknown publisher warning. No certificate installation is required.\n\nDelete project permanently removes the dedicated project folder and all its contents.\n\nWindows SHA-256\n\n'+asset['digest'][7:]
    existing = post('releases',dict(tag_name=tag,target_commitish=sha,draft=True,
                                    name='Singlight Studio '+version,body=body))
if existing['draft']:
    check(tuple(map(int,version.split('.'))) > tuple(map(int,api('releases/latest')['tag_name'].lstrip('v').split('.'))), 'Newer release already exists')
    check(existing['target_commitish']==sha,'Different draft target')
    for file in (binary,source):
        if not any(a['name']==file.name for a in existing['assets']):
            gh('release','upload',tag,str(file))
    uploaded = api('releases/'+str(existing['id']))['assets']
    check({a['name']:a['digest'] for a in uploaded}=={f.name:digest(f) for f in (binary,source)},'Draft assets mismatch')
    gh('release','edit',tag,'--draft=false','--latest')
# GitHub may briefly serve the previous release after a draft is published.
for delay in (0, 2, 4, 8, 16):
    if delay:
        time.sleep(delay)
    latest = api('releases/latest')
    if latest['tag_name']==tag:
        break
check(latest['tag_name']==tag and api('commits/'+tag)['sha']==sha, 'Latest release mismatch')
for f in (binary,source):
    item, = [a for a in latest['assets'] if a['name']==f.name]
    check(item['digest']==digest(f),'Release checksum mismatch')
    subprocess.run(['curl','-fsSL','--retry','4','--retry-all-errors','-o','public.zip',item['browser_download_url']],check=True)
    check(digest('public.zip')==digest(f),'Public download mismatch')
# GitHub records downloads per asset. Check the website copy by metadata
# so release verification never increments the website download counter.
if not any(a['name']==web.name for a in latest['assets']):
    web.hardlink_to(binary)
    gh('release','upload',tag,str(web))
uploaded = api('releases/'+str(latest['id']))['assets']
item, = [a for a in uploaded if a['name']==web.name]
check(item['state']=='uploaded' and item['digest']==asset['digest'] and
      item['size']==binary.stat().st_size and item['browser_download_url'] in page,
      'Website download mismatch')
base = os.environ['GITHUB_SHA']
tree = api('git/commits/'+base)['tree']['sha']
entries = [dict(path=name,mode='100644',type='blob',content=body) for name,body in [('index.html',page),('tutorial.html',tutorial),('studio-guide.txt',guide)]]
new = post('git/trees',dict(base_tree=tree,tree=entries))['sha']
commit = base
if new!=tree:
    commit = post('git/commits',dict(message='Publish Singlight '+version,parents=[base],tree=new))['sha']
    gh('api','-X','PATCH',root+'git/refs/heads/main','-f','sha='+commit,'-F','force=false')
gh('api','-X','POST',root+'pages/builds')
print('Published', tag, 'from', sha, flush=True)
site = api('pages')['html_url'].rstrip('/')+'/'
for delay in (5,10,15,20,30,45,60,90):
    time.sleep(delay)
    response = subprocess.run(['curl','-fsSL','--max-time','20',site+'?build='+commit+'&attempt='+str(delay)],capture_output=True)
    if response.returncode == 0 and f'/releases/download/{tag}/{web}' in response.stdout.decode('utf-8',errors='replace'):
        break
else:
    raise SystemExit('Public download link has not appeared on Pages. Retry this job to check deployment.')
print('Verified website links, website asset checksum and both public downloads:',site)
