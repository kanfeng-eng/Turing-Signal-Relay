namespace Tsr.NextAdjudication;

public readonly record struct ControlWindow(int Opens,int Closes,int HalfPointReward,string Lane);
public readonly record struct ControlProgress(int Lead,int Began,int Held,int Winner,int Captured,int Red,int Blue)
{
    public static ControlProgress Empty => new(-1,-1,0,-1,-1,0,0);
}
public readonly record struct ControlUpdate(ControlProgress Progress, string[] Events, int AwardedHalfPoints);
public readonly record struct DuelProgress(int Began,int Held,int Winner,bool AttackerOnHub,bool Connected,bool Defending)
{
    public static DuelProgress Empty => new(-1,0,-1,false,false,false);
}

public static class Contention
{
    // Integers and exact boundaries, not displayed seconds or approximate points.
    public static ControlUpdate Advance(ControlWindow window, ControlProgress old, int tick, int redConnected, int blueConnected)
    {
        if(old.Winner>=0||tick<window.Opens||tick>window.Closes)return new(old,[],0);
        string lane=" lane="+window.Lane;
        if(tick==window.Closes)return new(old with {Lead=-1,Began=-1,Held=0,Red=0,Blue=0},["frontline-closed"+lane],0);
        var events=new List<string>(3);
        if(tick==window.Opens)events.Add("frontline-opened"+lane);
        int strongest=Math.Max(redConnected,blueConnected);
        int occupied=redConnected==blueConnected||strongest<2?-1:redConnected>blueConnected?0:1;
        var next=old with {Red=redConnected,Blue=blueConnected};
        if(occupied!=old.Lead)
        {
            if(old.Lead>=0)events.Add("frontline-interrupted"+lane+" side="+old.Lead);
            next=next with {Lead=occupied,Began=occupied<0?-1:tick,Held=0};
        }
        if(next.Lead>=0)next=next with {Held=tick-next.Began};
        if(next.Held<80)return new(next,events.ToArray(),0);
        events.Add("frontline-captured"+lane+" side="+next.Lead);
        return new(next with {Winner=next.Lead,Captured=tick},events.ToArray(),window.HalfPointReward);
    }

    public static DuelProgress DecideDuel(DuelProgress prior,int tick,bool attackerOnHub,bool attackerConnected,bool defenderConnected)
    {
        bool permits=attackerOnHub&&attackerConnected&&!defenderConnected;
        int started=permits?(prior.Began>=0?prior.Began:tick):-1;
        int span=started<0?0:tick-started;
        int side=span>=100?0:prior.Winner>=0?prior.Winner:tick>=1800?1:-1;
        return new(started,span,side,attackerOnHub,attackerConnected,defenderConnected);
    }
}
