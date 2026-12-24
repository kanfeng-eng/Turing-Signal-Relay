from pathlib import Path
import base64,hashlib,io,json,re,tarfile,urllib.request,urllib.parse
root=Path(r'C:/Users/Example/Desktop/图灵杯');stage=root/'artifacts/platform-ui-20261203';dest=root/'server/Platform/wwwroot/vendor/tabler/1.8.0';dest.mkdir(parents=True,exist_ok=True)
with urllib.request.urlopen('https://registry.npmjs.org/@tabler/core/1.8.0',timeout=30) as r:meta=json.load(r)
data=(stage/'tabler-core-1.8.0.tgz').read_bytes();algorithm,wanted=meta['dist']['integrity'].split('-',1);assert base64.b64encode(hashlib.new(algorithm,data).digest()).decode()==wanted
items=[];svgs={}
def local_svg(match):
    value=match.group(1).strip('\"\'')
    if not value.startswith('data:image/svg+xml,'):return match.group(0)
    svg=urllib.parse.unquote(value.split(',',1)[1]).encode();name='shape-'+hashlib.sha256(svg).hexdigest()[:16]+'.svg';svgs[name]=svg
    return 'url("./'+name+'")'
with tarfile.open(fileobj=io.BytesIO(data),mode='r:gz') as tar:
    for source,target in [('package/dist/css/tabler.min.css','tabler.min.css'),('package/dist/js/tabler.min.js','tabler.min.js')]:
        raw=tar.extractfile(source).read();content=raw
        if target.endswith('.css'):
            text=raw.decode();text=re.sub(r'@import\s+(?:url\()?[^;]*(?:https?:)?//[^;]*;','',text);text=re.sub(r'/\*# sourceMappingURL=.*?\*/','',text);text=re.sub(r'url\(([^)]+)\)',local_svg,text);content=text.encode()
        else:content=re.sub(rb'//# sourceMappingURL=.*',b'',raw)
        (dest/target).write_bytes(content);items.append({'sourcePath':source,'file':target,'upstreamSha256':hashlib.sha256(raw).hexdigest(),'sha256':hashlib.sha256(content).hexdigest(),'bytes':len(content),'changes':'Localize embedded SVG backgrounds for same-origin CSP; remove remote font @import and absent source maps' if target.endswith('.css') else 'Remove absent source map reference'})
license_url='https://raw.githubusercontent.com/tabler/tabler/b950175211a4c1b9e6e36651e76b848d2633c673/LICENSE'
with urllib.request.urlopen(license_url,timeout=30) as r:license_data=r.read()
assert b'The MIT License' in license_data
(dest/'LICENSE').write_bytes(license_data);items.append({'sourceUrl':license_url,'file':'LICENSE','sha256':hashlib.sha256(license_data).hexdigest(),'bytes':len(license_data),'changes':'Unmodified'})
for name,svg in sorted(svgs.items()):(dest/name).write_bytes(svg);items.append({'file':name,'sha256':hashlib.sha256(svg).hexdigest(),'bytes':len(svg),'sourcePath':'Embedded SVG from package/dist/css/tabler.min.css','changes':'Decode as same-origin SVG asset'})
source={'name':'@tabler/core','version':'1.8.0','license':'MIT','repository':'https://github.com/tabler/tabler','release':'https://github.com/tabler/tabler/releases/tag/%40tabler%2Fcore%401.8.0','tarball':meta['dist']['tarball'],'tarballIntegrity':meta['dist']['integrity'],'tarballSha256':hashlib.sha256(data).hexdigest(),'files':items,'excluded':'All dist/libs demo plugins, including ApexCharts; no external fonts or CDN dependencies'}
(dest/'SOURCE.json').write_text(json.dumps(source,indent=2)+'\n',encoding='utf-8');print('TABLER_VENDOR_VERIFIED version=1.8.0 files='+str(len(items))+' bytes='+str(sum(i['bytes'] for i in items)))
