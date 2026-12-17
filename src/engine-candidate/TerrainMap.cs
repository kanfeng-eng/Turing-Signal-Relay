using System;
using System.Collections.Generic;
using System.Linq;
namespace TuringSignalRelay
{
 public sealed class RelayMap
 {
  const int N=96;
  readonly RelayMapData model;
  public GridMap Grid {get;private set;}
  public string Hash {get;private set;}
  static RelayMapData Clone(RelayMapData m)=>new RelayMapData{mapVersion=m.mapVersion,width=m.width,height=m.height,rows=m.rows.ToArray(),sites=m.sites.Select(x=>x?.Copy()).ToArray(),crossings=m.crossings.Select(x=>x?.Copy()).ToArray()};
  public RelayMap(RelayMapData source)
  {
   if(source==null||source.mapVersion!="map-v1"||source.width!=N||source.height!=N||source.rows?.Length!=N||source.sites==null||source.crossings==null)
    throw new ArgumentException("Expected the complete map-v1 definition.");
   model=Clone(source);
   if(model.rows.Any(r=>r?.Length!=N))throw new ArgumentException("Invalid terrain row.");
   var tiles=model.rows.SelectMany(r=>r.Select(Decode)).ToArray();
   if(!tiles.SequenceEqual(tiles.Reverse()))throw new ArgumentException("Terrain is not rotationally symmetric.");
   TerrainKind Cell(GridPosition p)=>tiles[p.Y*N+p.X];
   var sites=model.sites;
   var seen=new HashSet<int>();
   foreach(var s in sites)
   {
    bool neutral=s?.kind is "hub" or "central-depot";
    if(s==null||!seen.Add(s.id)||s.id<0||s.side is < -1 or >1||!Inside(new GridPosition(s.x,s.y))||
       Cell(new GridPosition(s.x,s.y))==TerrainKind.River||(!neutral&&s.kind is not ("headquarters" or "report" or "depot")))
     throw new ArgumentException("Invalid map site.");
    if(neutral!=(s.side==-1))throw new ArgumentException("Invalid site ownership.");
    if(!sites.Any(o=>o!=null&&o.kind==s.kind&&o.side==(neutral?-1:s.side^1)&&o.x==N-1-s.x&&o.y==N-1-s.y))
     throw new ArgumentException("Unpaired map site.");
   }
   Dictionary<string,int> counts=new Dictionary<string,int>{{"headquarters",1},{"report",3},{"depot",2}};
   if(Enumerable.Range(0,2).Any(side=>counts.Any(k=>sites.Count(s=>s.side==side&&s.kind==k.Key)!=k.Value)))throw new ArgumentException("Incorrect site count.");
   var hubs=sites.Where(s=>s.kind=="hub").ToArray();
   if(hubs.Length!=4||hubs.Any(s=>s.x is <47 or >48 || s.y is <47 or >48)||!sites.Any(s=>s.kind=="central-depot"))
    throw new ArgumentException("Missing central regions.");
   seen.Clear();
   foreach(var c in model.crossings)
   {
    if(c==null||!seen.Add(c.id)||c.id<0||c.kind<CrossingKind.RopeBridge||c.kind>CrossingKind.BuiltBridge)
     throw new ArgumentException("Invalid crossing.");
    var a=From(c);var b=To(c);
    long dx=Math.Abs((long)a.X-b.X),dy=Math.Abs((long)a.Y-b.Y);
    if(!Inside(a)||!Inside(b)||!((dx==2&&dy==0)||(dx==0&&dy==2))||
       Cell(a)==TerrainKind.River||Cell(b)==TerrainKind.River||Cell(new GridPosition((a.X+b.X)/2,(a.Y+b.Y)/2))!=TerrainKind.River||
       c.enabled==(c.kind==CrossingKind.BuiltBridge))throw new ArgumentException("Invalid crossing.");
    if(!model.crossings.Any(o=>o!=null&&o.kind==c.kind&&o.enabled==c.enabled&&Links(o,Flip(a),Flip(b))))
     throw new ArgumentException("Unpaired crossing.");
   }
   if(Enum.GetValues(typeof(CrossingKind)).Cast<CrossingKind>().Any(k=>model.crossings.Count(c=>c.kind==k)!=(k==CrossingKind.BuiltBridge?6:2)))
    throw new ArgumentException("Incorrect crossing count.");
   model.sites=sites.OrderBy(s=>s.id).ToArray();
   model.crossings=model.crossings.OrderBy(c=>c.id).ToArray();
   Grid=new GridMap(N,N,tiles,model.crossings);
   CheckRoutes();
   Hash=RelayStateHash.Map(model);
  }
  static TerrainKind Decode(char c)=>c switch {'0'=>TerrainKind.Grass,'1'=>TerrainKind.Road,'2'=>TerrainKind.River,'3'=>TerrainKind.Mountain,_=>throw new ArgumentException("Invalid terrain code.")};
  static bool Inside(GridPosition p)=>(uint)p.X<N&&(uint)p.Y<N;
  static GridPosition From(CrossingDefinition c)=>new GridPosition(c.fromX,c.fromY);
  static GridPosition To(CrossingDefinition c)=>new GridPosition(c.toX,c.toY);
  static GridPosition Flip(GridPosition p)=>new GridPosition(N-1-p.X,N-1-p.Y);
  static bool Links(CrossingDefinition c,GridPosition a,GridPosition b)=>(a.Equals(From(c))&&b.Equals(To(c)))||(b.Equals(From(c))&&a.Equals(To(c)));
  public RelayMapData Export()=>Clone(model);
  public RelaySite Headquarters(int side)=>model.sites.FirstOrDefault(s=>s.kind=="headquarters"&&s.side==side)?.Copy()??throw new ArgumentOutOfRangeException(nameof(side));
  public RelaySite[] Reports(int side)=>model.sites.Where(s=>s.kind=="report"&&s.side==side).Select(s=>s.Copy()).ToArray();
  public bool SharedCell(int x,int y)=>model.sites.Any(s=>s.x==x&&s.y==y);
  public CrossingDefinition Crossing(int x,int y,int toX,int toY)=>Grid.Crossings.FirstOrDefault(c=>c.enabled&&Links(c,new GridPosition(x,y),new GridPosition(toX,toY)))?.Copy();
  public void SynchronizeBridges(List<RelayBuiltBridge> bridges)
  {
   var built=new HashSet<int>(bridges.Select(b=>b.crossingId));
   foreach(var c in Grid.Crossings.Where(c=>c.kind==CrossingKind.BuiltBridge))c.enabled=built.Contains(c.id);
  }
  public static bool FerryOpen(int tick,RelayRuleParameters parameters=null)
  {
   var p=parameters??new RelayRuleParameters();
   if(tick<p.ferryFirstTick)return false;
   return unchecked(tick-p.ferryFirstTick)%p.ferryPeriodTicks<p.ferryOpenTicks;
  }
  void CheckRoutes()
  {
   var q=new Queue<GridPosition>();
   var reached=new HashSet<GridPosition>();
   var paths=model.crossings.Where(c=>c.kind==CrossingKind.RopeBridge).ToArray();
   void Visit(GridPosition p)
   {
    if(Inside(p)&&Grid.At(p)!=TerrainKind.River&&reached.Add(p))q.Enqueue(p);
   }
   var start=Headquarters(0);Visit(new GridPosition(start.x,start.y));
   while(q.Count>0)
   {
    var p=q.Dequeue();
    Visit(new GridPosition(p.X+1,p.Y));Visit(new GridPosition(p.X-1,p.Y));
    Visit(new GridPosition(p.X,p.Y+1));Visit(new GridPosition(p.X,p.Y-1));
    foreach(var c in paths)
    {
     if(p.Equals(From(c)))Visit(To(c));
     if(p.Equals(To(c)))Visit(From(c));
    }
   }
   if(model.sites.Any(s=>!reached.Contains(new GridPosition(s.x,s.y))))throw new ArgumentException("Map site is unreachable at match start.");
  }
 }
}

