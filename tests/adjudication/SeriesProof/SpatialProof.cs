using TuringSignalRelay;
using Tsr.NextAdjudication;

internal static class SpatialProof
{
    internal static void Run(RelayMapData initial,RelayConfig full)
    {
        int scenarios=0,cells=0,receivers=0,links=0,faults=0;
        var rnd=new Random(47233);
        foreach(var m in new[]{initial,RelayDuelDefinition.Map()})
        {
            var cfg=m==initial?full:RelayDuelDefinition.Configuration(full);
            var map=new RelayMap(m);
            var engine=new RelayMatchEngine(cfg,m);
            for(int k=0;k<241;k++)
            {
                var s=engine.GetSnapshot();
                if(k>0)
                {
                    // Reposition only copies of real units for finite boundary coverage, no game mutations.
                    foreach(var u in s.units)
                    {
                        u.x=rnd.Next(96);u.y=rnd.Next(96);
                        u.stationActive=(u.id+k)%3!=0;u.suppressedUntilTick=(u.id+k)%4==0?s.tick+1:s.tick;
                    }
                    s.weatherReduction=k%17;
                    if(k%3==0&&s.units.Count>=2)
                    {
                        // Range==0 and both teams share the coordinate, no cross-team graph edge.
                        foreach(var unit in s.units){unit.x=0;unit.y=0;}
                    }
                }
                RadioNetwork.Rebuild(s,m);
                var rs=s.nodes.Select(n=>new Radio(n.id,n.side,new(n.x,n.y),n.radius,n.active,n.kind=="headquarters")).Reverse();
                var result=Topology.Join(rs);
                if(!result.Edges.SequenceEqual(s.links.Select(x=>new Edge(x.from,x.to)))||
                    !result.ReachedBase.SequenceEqual(s.nodes.Select(x=>x.connectedToHome)))
                    throw new InvalidDataException("Radio edge or closure differential.");
                links+=result.Edges.Length;
                for(int i=0;i<62;i++)
                {
                    int x=i<s.nodes.Count?s.nodes[i].x:rnd.Next(96),y=i<s.nodes.Count?s.nodes[i].y:rnd.Next(96),side=i%2;
                    var receiver=RadioNetwork.Covering(s,side,x,y);
                    if(receiver?.id!=result.Receiver(side,new(x,y)))throw new InvalidDataException("Covering receiver differential.");
                    receivers++;
                }
                var fields=new List<Source>();
                for(int team=0;team<2;team++)
                {
                    var h=map.Headquarters(team);fields.Add(new(team,new(h.x,h.y),(cfg.parameters ?? new RelayRuleParameters()).headquartersVision));
                }
                fields.AddRange(s.units.Select(u=>new Source(u.side,new(u.x,u.y),VisibilitySystem.Radius(u.role,(cfg.parameters ?? new RelayRuleParameters())))).Reverse());
                var grid=Topology.VisibleGrid(96,96,fields);
                if(!grid.SequenceEqual(VisibilitySystem.Masks(map,s)))throw new InvalidDataException("Visibility mask differential.");
                cells+=grid.Length;
                scenarios++;
            }
        }
        try { _=Topology.Join([new(1,0,new(0,0),1,true),new(1,1,new(0,0),1,true)]); }
        catch(ArgumentException){faults++;}
        if(faults!=1)throw new InvalidDataException("Duplicate ID should be rejected.");
        Console.WriteLine($"R4_SPATIAL_PROOF_PASS scenarios={scenarios} cells={cells} receiver_checks={receivers} edges={links}; compare only");
    }
}
