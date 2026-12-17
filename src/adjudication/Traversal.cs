namespace Tsr.NextAdjudication;

public readonly record struct Passage(Location Start,Location End,int Ticks,bool Open);
public sealed record PathResult(bool Found,int Ticks,Location[] Cells);
public sealed class TraversalGrid
{
    readonly int[] terrainCost;
    readonly Passage[] passages;
    readonly List<(int To,int Cost)>[] joins;
    readonly int minimum;
    public int Width{get;} public int Height{get;}
    public TraversalGrid(int width,int height,int[] terrainCost,Passage[] passages,int minimumTerrainTick)
    {
        if(width is <1 or >96||height is <1 or >96||terrainCost.Length!=width*height||
           minimumTerrainTick<1||terrainCost.Any(c=>c<0||(c>0&&c<minimumTerrainTick)))throw new ArgumentException("Invalid planar grid.");
        Width=width;Height=height;this.terrainCost=terrainCost.ToArray();this.passages=passages.ToArray();
        joins=Enumerable.Range(0,Width*Height).Select(_=>new List<(int,int)>()).ToArray();
        foreach(var p in this.passages)
        {
            if(p.Ticks<1)throw new ArgumentException("Invalid passage duration.");
            if(!p.Open||!InBounds(p.Start)||!InBounds(p.End))continue;
            int a=Id(p.Start),b=Id(p.End);
            joins[a].Add((b,p.Ticks));
            if(a!=b)joins[b].Add((a,p.Ticks));
        }
        // A disabled crossing can still reduce the R3 heuristic without adding
        // an edge. Keeping it in the lower bound preserves selected tie paths.
        minimum=this.passages.Aggregate(minimumTerrainTick,(m,x)=>Math.Min(m,x.Ticks/2));
    }
    bool InBounds(Location p)=>p.X>=0&&p.X<Width&&p.Y>=0&&p.Y<Height;
    int Id(Location p)=>p.Y*Width+p.X;
    Location Cell(int id)=>new(id%Width,id/Width);
    static readonly (int X,int Y)[] Steps=[(-1,0),(0,-1),(1,0),(0,1)];
    public PathResult Route(Location start,Location target,int team,IReadOnlySet<int>? blocked=null)
    {
        if(team is not (0 or 1))throw new ArgumentOutOfRangeException(nameof(team));
        if(!InBounds(start)||!InBounds(target))return new(false,0,[]);
        int first=Id(start),last=Id(target);
        if(terrainCost[first]==0||terrainCost[last]==0||first!=last&&blocked?.Contains(last)==true)return new(false,0,[]);
        int count=terrainCost.Length;
        var g=new int[count];Array.Fill(g,int.MaxValue);
        var prior=new int[count];Array.Fill(prior,-1);
        var todo=new PriorityQueue<(int Cell,int Cost),(int Approximate,int SeatRank,int Travel)>();
        void Push(int at,int cost)
        {
            var cell=Cell(at);
            int h=minimum*(Math.Abs(cell.X-target.X)+Math.Abs(cell.Y-target.Y));
            todo.Enqueue((at,cost),(cost+h,team==0?at:count-1-at,cost));
        }
        g[first]=0;Push(first,0);
        while(todo.TryDequeue(out var current,out _))
        {
            if(current.Cost!=g[current.Cell])continue;
            if(current.Cell==last)
            {
                var reverse=new Stack<Location>();
                for(int i=last;i!=first;i=prior[i])reverse.Push(Cell(i));
                return new(true,current.Cost,reverse.ToArray());
            }
            var p=Cell(current.Cell);
            void Improve(int at,int cost)
            {
                if(terrainCost[at]==0||blocked?.Contains(at)==true)return;
                int sum=current.Cost+cost;
                // Keep first encountered predecessor on ties.
                if(sum>=g[at])return;
                g[at]=sum;prior[at]=current.Cell;Push(at,sum);
            }
            int sign=team==0?1:-1;
            foreach(var delta in Steps)
            {
                var n=new Location(p.X+sign*delta.X,p.Y+sign*delta.Y);
                if(InBounds(n)){int at=Id(n);Improve(at,terrainCost[at]);}
            }
            foreach(var (at,cost) in joins[current.Cell])Improve(at,cost);
        }
        return new(false,0,[]);
    }
}
