from pathlib import Path
import csv,sys,math,statistics,shutil,json,re,zlib,hashlib
root=Path(sys.argv[1])
qa=Path(__file__).parent
src=qa/'artifacts'/'p2'
dst=root/'复核数据'
report=root/'P2评审报告.md'
md=report.read_text(encoding='utf-8')
stats={}
changes=[]
def digest(p):return hashlib.sha256(p.read_bytes()).hexdigest()
for p in (root/'实机截图').glob('*.png'):
    b=(src/p.name).read_bytes()
    assert b.startswith(b'\x89PNG\r\n\x1a\n') and b[-8:-4]==b'IEND'
    pos=8
    while pos<len(b):
        l=int.from_bytes(b[pos:pos+4],'big')
        assert zlib.crc32(b[pos+4:pos+8+l])==int.from_bytes(b[pos+8+l:pos+12+l],'big')
        pos+=l+12
    if digest(src/p.name)!=digest(p):
        changes.append(p.name)
        shutil.copy2(src/p.name,p)
print('Updated images',changes)
for f in src.glob('*.csv'):shutil.copy2(f,dst/f.name)
for n,title in [('old','Windows 旧版'),('p2','Windows P2'),('webgl-old','WebGL 旧版'),('webgl','WebGL P2')]:
    rows=list(csv.DictReader((dst/(n+'.csv')).open(encoding='utf-8-sig')))
    r={'samples':len(rows),'ticks':[int(rows[i]['tick']) for i in (0,-1)]}
    for key in ('draw_calls','triangles','texture_bytes','frame_ms','live_texture_handles'):
        if key not in rows[0]: continue
        v=sorted(float(row[key])/(1048576 if key=='texture_bytes' else 1) for row in rows)
        r['texture_MiB' if key=='texture_bytes' else key]=[round(x,4) for x in (statistics.median(v),v[math.ceil(.95*len(v))-1],v[-1])]
    stats[n]=r
    def both(k):return f'{r[k][0]:,.0f} / {r[k][2]:,.0f}'
    tex=f"{r['texture_MiB'][2]:.2f} MiB" if 'texture_MiB' in r else f"{r['live_texture_handles'][2]:.0f} 个纹理句柄"
    data=f"|{title}|{both('draw_calls')}|{both('triangles')}|{tex}|{r['frame_ms'][0]:.2f} / {r['frame_ms'][1]:.2f}|"
    md,count=re.subn(r'^\|'+title+r'\|.*$',data,md,flags=re.M)
    assert count==1
    print(n,data,r['samples'],r['ticks'])
md=md.replace('每版 2,162 个有效帧',f"旧版 {stats['webgl-old']['samples']:,} 帧、P2 {stats['webgl']['samples']:,} 帧")
md=md.replace('仅余 3 次',f"余 {60-int(stats['webgl']['draw_calls'][-1])} 次")
md=md.replace('### 画面索引','若直接在 Unity 打开源码快照，未生成旧角色预制体时仍会显示 P2，旧版对照按钮会隐藏。评审目录中的预览已包含两套资源。已单独在没有旧美术资源的工程副本运行交互检查。\n\n### 画面索引')
report.write_text(md,encoding='utf-8')
(dst/'summary.json').write_text(json.dumps({'order':['median','p95','max'],'results':stats},indent=2)+'\n')
for s in re.findall(r'\]\(([^)]+)\)',md):assert (root/s).is_file()
for n in ['regular','attack','defense']:
    assert digest(src/(n+'.replay.json'))==digest(root/'回放'/(n+'.replay.json'))
    assert list(csv.DictReader((src/(n+'.csv')).open(encoding='utf-8-sig')))[-1]['hash'] in md
print('References, screenshots and endings verified.')
