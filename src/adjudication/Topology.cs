namespace Tsr.NextAdjudication;

public readonly record struct Location(int X,int Y);
public readonly record struct Source(int Team,Location At,int Radius);
public sealed record Radio(int Id,int Team,Location At,int Radius,bool Enabled,bool IsBase=false);
public readonly record struct Edge(int First,int Second);
public sealed record RadioFrame(Radio[] Radios, Edge[] Edges, bool[] ReachedBase)
{
    public int? Receiver(int team,Location point) =>
        Enumerable.Range(0,Radios.Length)
            .Where(i=>ReachedBase[i]&&Radios[i].Enabled&&Radios[i].Team==team&&Topology.InRange(Radios[i].At, point,Radios[i].Radius))
            .Select(i=>(int?)Radios[i].Id).FirstOrDefault();
}

public static class Topology
{
    internal static bool InRange(Location a,Location b,int radius)
    {
        if(radius<0)return false;
        long dx=(long)a.X-b.X,dy=(long)a.Y-b.Y;
        if(Math.Abs(dx)>radius||Math.Abs(dy)>radius)return false;
        return dx*dx+dy*dy<=(long)radius*radius;
    }

    // Build graph in stable published order; reduce connected components independently
    // with union-find rather than the original adjacency walk.
    public static RadioFrame Join(IEnumerable<Radio> input)
    {
        var radios=input.OrderBy(x=>x.Id).ToArray();
        if(radios.Select(x=>x.Id).Distinct().Count()!=radios.Length)throw new ArgumentException("Duplicate radio ID.");
        var root=Enumerable.Range(0,radios.Length).ToArray();var depth=new int[root.Length];
        int Leader(int i)
        {
            while(i!=root[i]) { root[i]=root[root[i]];i=root[i]; }
            return i;
        }
        void Link(int a,int b)
        {
            a=Leader(a);b=Leader(b);
            if(a==b)return;
            if(depth[a]<depth[b])root[a]=b;
            else {root[b]=a;if(depth[a]==depth[b])depth[a]++;}
        }
        var edges=new List<Edge>();
        for(int i=0;i<radios.Length;i++)
        {
            var a=radios[i];
            if(!a.Enabled)continue;
            for(int j=i+1;j<radios.Length;j++)
            {
                var b=radios[j];
                if(a.Team!=b.Team||!b.Enabled||!InRange(a.At,b.At,Math.Min(a.Radius,b.Radius)))continue;
                edges.Add(new(a.Id,b.Id));Link(i,j);
            }
        }
        var bases=Enumerable.Range(0,radios.Length).Where(i=>radios[i].IsBase).Select(Leader).ToHashSet();
        return new(radios,edges.ToArray(),Enumerable.Range(0,radios.Length).Select(i=>bases.Contains(Leader(i))).ToArray());
    }

    // Per-cell public masks: nothing from another team's command stream enters the calculation.
    public static int[] VisibleGrid(int width,int height,IEnumerable<Source> sensors)
    {
        if(width is < 1 or > 512||height is < 1 or > 512)throw new ArgumentOutOfRangeException(nameof(width));
        var masks=new int[width*height];
        foreach(var s in sensors)
        {
            if(s.Team is not (0 or 1)||s.Radius is < 0 or > 512||
                s.At.X<0||s.At.X>=width||s.At.Y<0||s.At.Y>=height) throw new ArgumentException("Invalid visibility source.");
            for(int dy=Math.Max(-s.Radius,-s.At.Y);dy<=Math.Min(s.Radius,height-1-s.At.Y);dy++)
            {
                // Integer boundary protection avoids off-by-one at exact diagonal rings.
                int limit=(int)Math.Sqrt(s.Radius*s.Radius-dy*dy);
                int left=Math.Max(0,s.At.X-limit),right=Math.Min(width-1,s.At.X+limit);
                for(int x=left;x<=right;x++)masks[(s.At.Y+dy)*width+x]|=1<<s.Team;
            }
        }
        return masks;
    }
}
