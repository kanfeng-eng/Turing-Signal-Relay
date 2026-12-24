import csv,math,statistics,json,pathlib,sys
q=pathlib.Path(__file__).parent
def percentile(values,p):
    return sorted(values)[math.ceil(len(values)*p)-1]
def values(rows,key):return [float(r[key]) for r in rows]
all={}
for platform,folder in [('Windows','measure'),('Edge','edge')]:
  for mode in ('ordinary','finals'):
    where=q/folder
    case=platform+'-'+mode
    if not (where/(mode+'-5.csv')).exists():continue
    cold=[];rounds=[]
    for i in range(1,6):
      path=where/f'{mode}-{i}'
      if platform=='Windows':
        cold.append(float(path.with_suffix('.txt').read_text().splitlines()[0]))
      else:cold.append(json.loads(path.with_suffix('.json').read_text())['ms'])
      if i<3:continue
      rows=list(csv.DictReader(path.with_suffix('.csv').open()))
      frames=values(rows,'frameMs')
      texKey='textureBytes' if platform=='Windows' else 'textureHandles'
      duration=(float(rows[-1]['seconds']) if platform=='Windows' else (float(rows[-1]['timestampMs'])-float(rows[0]['timestampMs']))/1000)
      assert duration>=59.999 and int(rows[-1]['tick'])-int(rows[0]['tick'])>=550
      record=dict(round=i-2,seconds=round(duration,3),samples=len(rows),start=rows[0]['tick'],end=rows[-1]['tick'],rt=rows[0].get('rt') or 'x'.join(rows[0][k] for k in ('rtWidth','rtHeight','msaa')),p95=round(percentile(frames,.95),3),p50=round(percentile(frames,.50),3),lod=sorted(set(r['low'] for r in rows)),tier=sorted(set(r['step'] for r in rows)))
      for key in ['draws','triangles',texKey]:
        vals=values(rows,key);record[key]=[int(min(vals)),int(statistics.median(vals)),int(max(vals))]
      rounds.append(record)
    all[case]=dict(coldMs=[round(t,1) for t in cold],medianMs=round(statistics.median(cold),1),rounds=rounds)
    print(case,all[case]['medianMs'],[r['p95'] for r in rounds],rounds[-1])
(q/'performance.json').write_text(json.dumps(all,indent=2))
