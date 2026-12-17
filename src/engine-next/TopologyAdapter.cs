using Next = Tsr.NextAdjudication;

namespace TuringSignalRelay;

public static class RadioNetwork
{
    public static int HomeId(int side) => 10000 + side;
    public static void Rebuild(RelayState state, RelayMapData map)
    {
        var nodes = new Dictionary<int, RelayRadioNode>();
        int communicator = Math.Max(0, state.ruleParameters.communicatorRadius - state.weatherReduction);
        foreach (var site in map.sites)
            if (site.kind == "headquarters") nodes.Add(HomeId(site.side), new RelayRadioNode {
                id=HomeId(site.side), x=site.x, y=site.y, side=site.side, kind="headquarters", radius=communicator, active=true });
        foreach (var unit in state.units)
            if (unit.stationActive) nodes.Add(unit.id, new RelayRadioNode {
                id=unit.id, x=unit.x, y=unit.y, side=unit.side, kind="communicator", radius=communicator, active=state.tick>=unit.suppressedUntilTick });
        foreach (var station in state.stations)
            nodes.Add(20000+station.id, new RelayRadioNode { id=20000+station.id, x=station.x, y=station.y,
                side=station.side, kind="relay", radius=Math.Max(0,state.ruleParameters.relayRadius-state.weatherReduction),
                active=state.tick>=station.suppressedUntilTick });
        var frame=Next.Topology.Join(nodes.Values.Select(n=>new Next.Radio(n.id,n.side,new(n.x,n.y),n.radius,n.active,n.kind=="headquarters")));
        state.nodes.Clear();
        for(int i=0;i<frame.Radios.Length;i++)
        {
            var node=nodes[frame.Radios[i].Id]; node.connectedToHome=frame.ReachedBase[i]; state.nodes.Add(node);
        }
        state.links.Clear();
        foreach(var link in frame.Edges) state.links.Add(new RelayRadioLink { from=link.First, to=link.Second });
    }

    public static RelayRadioNode Covering(RelayState state, int side, int x, int y)
    {
        var point=new Next.Location(x,y);
        foreach(var n in state.nodes)
            if(n.side==side&&n.active&&n.connectedToHome&&Next.Topology.InRange(new(n.x,n.y),point,n.radius))return n;
        return null;
    }
}

public static class VisibilitySystem
{
    static IEnumerable<Next.Source> Sensors(RelayMap map,RelayState state,int side)
    {
        var home=map.Headquarters(side);
        yield return new(side,new(home.x,home.y),state.ruleParameters.headquartersVision);
        foreach(var unit in state.units)
            if(unit.side==side) yield return new(side,new(unit.x,unit.y),Radius(unit.role,state.ruleParameters));
    }
    public static bool Visible(RelayMap map,RelayState state,int side,int x,int y)
    {
        foreach(var s in Sensors(map,state,side))
            if(Next.Topology.InRange(s.At,new(x,y),s.Radius))return true;
        return false;
    }
    public static int Radius(UnitRole role, RelayRuleParameters parameters=null)
    {
        parameters ??= new();
        return role switch { UnitRole.Communicator=>parameters.communicatorVision,
            UnitRole.Engineer=>parameters.engineerVision,_=>parameters.transporterVision };
    }
    public static int[] Masks(RelayMap map,RelayState state) =>
        Next.Topology.VisibleGrid(96,96,Sensors(map,state,0).Concat(Sensors(map,state,1)));
}