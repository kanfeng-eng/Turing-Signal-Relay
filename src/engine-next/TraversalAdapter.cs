using Next = Tsr.NextAdjudication;
[assembly: System.Runtime.CompilerServices.InternalsVisibleTo("TuringSignalRelay.Integration")]

namespace TuringSignalRelay;

public sealed class GridMap
{
    public int Width { get; }
    public int Height { get; }
    readonly TerrainKind[] terrain;
    internal readonly CrossingDefinition[] Crossings;
    internal RelayRuleParameters Parameters = new();
    public GridMap(int width,int height,TerrainKind[] cells):this(width,height,cells,[]){}
    public GridMap(int width,int height,TerrainKind[] cells,CrossingDefinition[] crossings)
    {
        if(width<1||height<1||width>96||height>96||cells==null||cells.Length!=width*height)
            throw new ArgumentException("Invalid grid dimensions.");
        if(cells.Any(c=>c<TerrainKind.Grass||c>TerrainKind.Mountain))throw new ArgumentException("Unknown terrain.");
        Width=width;Height=height;terrain=(TerrainKind[])cells.Clone();
        Crossings=Array.ConvertAll(crossings??throw new ArgumentNullException(nameof(crossings)),c=>c.Copy());
    }
    public bool Contains(GridPosition p)=>p.X>=0&&p.Y>=0&&p.X<Width&&p.Y<Height;
    public TerrainKind At(GridPosition p)=>Contains(p)?terrain[p.Y*Width+p.X]:throw new ArgumentOutOfRangeException(nameof(p));
    public static bool InRadius(GridPosition a,GridPosition b,int radius)
    {
        if(radius<0)throw new ArgumentOutOfRangeException(nameof(radius));
        return Next.Topology.InRange(new(a.X,a.Y),new(b.X,b.Y),radius);
    }
    internal int[] TerrainCosts(UnitRole role)=>terrain.Select(t=>t==TerrainKind.River?0:GridPathfinder.EnterTicks(t,role,Parameters)).ToArray();
}

public static class GridPathfinder
{
    public static int EnterTicks(TerrainKind terrain,UnitRole role,RelayRuleParameters parameters=null)
    {
        parameters??=new();
        int speed=role switch {UnitRole.Communicator=>parameters.communicatorSpeed,
            UnitRole.Engineer=>parameters.engineerSpeed,UnitRole.Transporter=>parameters.transporterSpeed,
            _=>throw new ArgumentOutOfRangeException(nameof(role))};
        int multiplier=terrain switch {TerrainKind.Road=>parameters.roadMultiplier,TerrainKind.Grass=>parameters.grassMultiplier,
            TerrainKind.Mountain=>parameters.mountainMultiplier,_=>throw new ArgumentException("Terrain cannot be entered.")};
        return (100*multiplier+speed-1)/speed;
    }

    public static int CrossingTicks(CrossingKind kind,UnitRole role,RelayRuleParameters parameters=null)
    {
        if(kind<CrossingKind.RopeBridge||kind>CrossingKind.BuiltBridge)throw new ArgumentOutOfRangeException(nameof(kind));
        parameters??=new();
        int ticks=kind==CrossingKind.Ferry?parameters.ferryTicks:kind==CrossingKind.RopeBridge?parameters.ropeBridgeTicks:parameters.builtBridgeTicks;
        return role==UnitRole.Transporter?ticks*parameters.transporterCrossingMultiplier:ticks;
    }

    public static bool TryFind(GridMap map,GridPosition start,GridPosition goal,UnitRole role,int side,ISet<int> blocked,out GridPosition[] path,out int costTicks)
    {
        ArgumentNullException.ThrowIfNull(map);
        if(side is not (0 or 1))throw new ArgumentOutOfRangeException(nameof(side));
        int minimum=new[]{TerrainKind.Road,TerrainKind.Grass,TerrainKind.Mountain}.Min(t=>EnterTicks(t,role,map.Parameters));
        var crossings=map.Crossings.Select(c=>new Next.Passage(new(c.fromX,c.fromY),new(c.toX,c.toY),CrossingTicks(c.kind,role,map.Parameters),c.enabled)).ToArray();
        var grid=new Next.TraversalGrid(map.Width,map.Height,map.TerrainCosts(role),crossings,minimum);
        var result=grid.Route(new(start.X,start.Y),new(goal.X,goal.Y),side,blocked is null ? null : blocked as IReadOnlySet<int> ?? new HashSet<int>(blocked));
        path=result.Cells.Select(c=>new GridPosition(c.X,c.Y)).ToArray();costTicks=result.Ticks;
        return result.Found;
    }
}