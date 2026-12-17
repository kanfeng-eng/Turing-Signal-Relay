using TuringSignalRelay;
using Tsr.NextAdjudication;

internal static class PathProof
{
    internal static void Run(RelayMapData living)
    {
        var random=new Random(20261218);int reachable=0,unreachable=0,steps=0;
        foreach(var map in new[]{living,RelayDuelDefinition.Map()})
        {
            var legacy=new RelayMap(map).Grid;
            foreach(var unit in new[]{UnitRole.Communicator,UnitRole.Engineer,UnitRole.Transporter})
            {
                int[] terrain=Enumerable.Range(0,legacy.Width*legacy.Height).Select(i=>{
                    var cell=legacy.At(new GridPosition(i%legacy.Width,i/legacy.Width));
                    return cell==TerrainKind.River?0:GridPathfinder.EnterTicks(cell,unit);
                }).ToArray();
                var passages=map.crossings.Select(c=>new Passage(new(c.fromX,c.fromY),new(c.toX,c.toY),
                    GridPathfinder.CrossingTicks(c.kind,unit),c.enabled)).ToArray();
                int min=new[]{TerrainKind.Grass,TerrainKind.Road,TerrainKind.Mountain}.Min(t=>GridPathfinder.EnterTicks(t,unit));
                var candidate=new TraversalGrid(legacy.Width,legacy.Height,terrain,passages,min);
                for(int n=0;n<140;n++)
                {
                    int X()=>random.Next(96);var from=new Location(X(),X());var target=n%13==0?from:new Location(X(),X());
                    if(n%9==0&&map.crossings.Length>0)
                    {
                        var c=map.crossings[n%map.crossings.Length];
                        from=new(c.fromX,c.fromY);target=new(c.toX,c.toY);
                    }
                    var blocked=Enumerable.Range(0,n%5==0?60:0).Select(_=>random.Next(96*96)).ToHashSet();
                    if(n%23==0)blocked.Add(target.Y*96+target.X);
                    if(n%27==0)from=new(-1,55);
                    int side=n%2;
                    bool old=GridPathfinder.TryFind(legacy,new GridPosition(from.X,from.Y),new GridPosition(target.X,target.Y),
                        unit,side,blocked,out var route,out int ticks);
                    var next=candidate.Route(from,target,side,blocked);
                    if(old!=next.Found||ticks!=next.Ticks||!route.Select(p=>new Location(p.X,p.Y)).SequenceEqual(next.Cells))
                        throw new InvalidDataException($"Route differential: {from} to {target}, side {side}, role {unit}.");
                    if(old)reachable++;else unreachable++;
                    steps+=route.Length;
                }
            }
        }
        if(reachable<50||unreachable<50)throw new InvalidDataException("Incomplete test coverage.");
        Console.WriteLine($"R4_PATH_PROOF_PASS routes={reachable+unreachable} reachable={reachable} unreachable={unreachable} compared_steps={steps}");
    }
}
