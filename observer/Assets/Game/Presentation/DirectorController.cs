using System;
using System.Collections.Generic;
using UnityEngine;

namespace TuringSignalRelay
{
    // The camera receives a current snapshot, never a playback or an interpolation target.
    internal sealed class DirectorController
    {
        public enum Shot { Wide, Crossing, Link, Front, Wings, Score, Pressure, Delivery, Hub, Finish }
        public bool Enabled {get; private set;}
        public bool StageMode {get; set;}
        public Shot Current {get; private set;}
        public bool Taking {get; private set;}
        readonly Dictionary<Vector2Int,float> regions=new Dictionary<Vector2Int,float>();
        ObserverFrame previous;
        int side,source,seek,subject=-1,peer=-1;
        float manualUntil,started,lastEvent,holdUntil,fromZoom,toZoom;
        Vector2 fromPan,toPan;
        bool lockedFrontActive;
        const float Dwell=2.6f;

        public void Enable(bool enabled)
        {
            Enabled=enabled;
            previous=null;
            Taking=false;
            lockedFrontActive=false;
            holdUntil=0;
            regions.Clear();
        }

        public void Interrupt(float now) => HoldManual(now, 8f);

        public void HoldManual(float now, float holdSeconds)
        {
            if(Enabled) manualUntil=now+Mathf.Max(0f,holdSeconds);
            Taking=false;
            lockedFrontActive=false;
            holdUntil=0;
            previous=null;
        }

        static ObserverEntity Visible(ObserverFrame f,int id,int side)
        {
            if(id>=0 && f!=null)
                foreach(var e in f.entities) if(e.id==id && f.Visible(e,side)) return e;
            return null;
        }

        static bool Connected(ObserverFrame f,int a,int b)
        {
            foreach(var l in f.links)
                if(l.connected && (l.from==a && l.to==b || l.from==b && l.to==a)) return true;
            return false;
        }

        static Vector2 Pos(ObserverEntity e)=>new Vector2(e.x+.5f,e.y+.5f);

        static bool IsContested(ObserverEntity zone)=>zone!=null && zone.label!=null && zone.label.Contains("争夺中");
        static bool IsCaptured(ObserverEntity zone)=>zone!=null && zone.label!=null && zone.label.Contains("已夺取");

        // Pure-function deterministic quintic smooth curve (zero deltaTime state, zero redraw on pause).
        static float Quintic(float u)
        {
            u=Mathf.Clamp01(u);
            return u*u*u*(u*(u*6f-15f)+10f);
        }

        Shot ChooseDefault(ObserverFrame f,out ObserverEntity a,out ObserverEntity b)
        {
            a=b=null;
            bool duel=f.rulesVersion.Contains(RelayDuelDefinition.FeatureSet);
            if(TableField.Outcome(f)>=0 || !duel && f.tick>=f.durationTicks) return Shot.Finish;
            ObserverEntity hub=null,front=null,other=null,crossing=null,walker=null,pressure=null,delivery=null;
            foreach(var e in f.entities)
            {
                if(!f.Visible(e,side)) continue;
                if(e.activity=="hub") hub=e;
                if(e.activity=="frontline" && TableField.Progress(e)>0)
                {
                    float p=TableField.Progress(e);
                    if(p>=1 && TableField.Progress(Visible(previous,e.id,side)??e)>=1) continue;
                    if(front==null || p>TableField.Progress(front)) {other=front;front=e;}
                    else other=e;
                }
                if(e.activity=="BuiltBridge:available")
                {
                    foreach(var u in f.entities)
                    {
                        if(u.kind>2 || !f.Visible(u,side) || u.activity!="move") continue;
                        var before=Visible(previous,u.id,side);
                        if(before==null) continue;
                        var delta=Pos(u)-Pos(before);
                        var d=Pos(u)-Pos(e);
                        if((duel?Mathf.Abs(d.y)<.05f && Mathf.Abs(d.x)<.98f && Mathf.Abs(delta.x)>.001f:
                                 Mathf.Abs(d.x)<.05f && Mathf.Abs(d.y)<.98f && Mathf.Abs(delta.y)>.001f))
                        {crossing=e;walker=u;break;}
                    }
                }
                if(e.suppressed || e.activity=="suppress") pressure=e;
                if(e.activity=="pickup" || e.activity=="deliverMaterials" || e.activity=="loadMsg" || e.activity=="deliverMsg")
                    delivery=e;
            }
            if(duel && hub!=null && (f.durationTicks-f.tick<=100 || f.hubProgressBySide[0]>0))
            {a=hub;return Shot.Hub;}
            if(other!=null && Mathf.Abs(front.x-other.x)>16) {a=front;b=other;return Shot.Wings;}
            if(front!=null && TableField.Progress(front)>=.65f) {a=front;return Shot.Front;}
            var focus=Visible(f,f.eventFocusId,side);
            if(previous!=null && focus!=null && focus.activity!="buildBridge" &&
                (f.scoreHalfPoints[0]!=previous.scoreHalfPoints[0] || f.scoreHalfPoints[1]!=previous.scoreHalfPoints[1]))
            {a=focus;return Shot.Score;}
            if(crossing!=null) {a=crossing;b=walker;return Shot.Crossing;}
            if(previous!=null)
            {
                // A broken edge may be absent entirely. Both endpoints must still be observable.
                for(int pass=0;pass<2;pass++)
                    foreach(var l in (pass==0?previous:f).links)
                    {
                        if(!l.connected) continue;
                        var x=Visible(f,l.from,side);var y=Visible(f,l.to,side);
                        if(x==null || y==null || Visible(previous,l.from,side)==null || Visible(previous,l.to,side)==null) continue;
                        if(Connected(pass==0?f:previous,l.from,l.to)) continue;
                        a=x;b=y;return Shot.Link;
                    }
            }
            if(pressure!=null) {a=pressure;return Shot.Pressure;}
            if(delivery!=null) {a=delivery;return Shot.Delivery;}
            return Shot.Wide;
        }

        Shot ChooseStage(ObserverFrame f,out ObserverEntity a,out ObserverEntity b,out float customZoom)
        {
            a=b=null;
            customZoom=0f;
            bool duel=f.rulesVersion.Contains(RelayDuelDefinition.FeatureSet);
            if(TableField.Outcome(f)>=0 || !duel && f.tick>=f.durationTicks) return Shot.Finish;
            if(!duel && f.tick<30) { customZoom=1.0f; return Shot.Wide; }

            ObserverEntity hub=null,westWing=null,eastWing=null,centerZone=null;
            ObserverEntity decoding=null,bridgeBuilder=null,crossing=null,walker=null,pressure=null,delivery=null;
            bool anyFrontlineOpen=false,anyHubDelivery=false;

            foreach(var e in f.entities)
            {
                if(!f.Visible(e,side)) continue;
                if(e.activity=="hub") hub=e;
                else if(e.activity=="frontline")
                {
                    anyFrontlineOpen=true;
                    if(e.x<42f) westWing=e;
                    else if(e.x>53f) eastWing=e;
                    else centerZone=e;
                }
                else if(e.kind==0 && e.activity=="decode" && decoding==null) decoding=e;
                else if(e.kind==1 && e.activity=="buildBridge" && bridgeBuilder==null) bridgeBuilder=e;
                else if(e.activity=="deliverMaterials") { anyHubDelivery=true; delivery=e; }
                else if(e.activity=="BuiltBridge:available")
                {
                    foreach(var u in f.entities)
                    {
                        if(u.kind>2 || !f.Visible(u,side) || u.activity!="move") continue;
                        var before=Visible(previous,u.id,side);
                        if(before==null) continue;
                        var delta=Pos(u)-Pos(before);
                        var d=Pos(u)-Pos(e);
                        if((duel?Mathf.Abs(d.y)<.05f && Mathf.Abs(d.x)<.98f && Mathf.Abs(delta.x)>.001f:
                                 Mathf.Abs(d.x)<.05f && Mathf.Abs(d.y)<.98f && Mathf.Abs(delta.y)>.001f))
                        {crossing=e;walker=u;break;}
                    }
                }
                if(e.suppressed || e.activity=="suppress") pressure=e;
                if(delivery==null && (e.activity=="pickup" || e.activity=="loadMsg" || e.activity=="deliverMsg"))
                    delivery=e;
            }

            // 1. Endgame Hub: strictly restricted in frontline mode to tick >= 8850 (after Wave 8) or no frontline open while delivering materials!
            if(duel && hub!=null && (f.durationTicks-f.tick<=100 || f.hubProgressBySide[0]>0))
            {
                a=hub; customZoom=1.8f; return Shot.Hub;
            }
            if(!duel && hub!=null && (f.tick>=8850 || (!anyFrontlineOpen && anyHubDelivery)))
            {
                a=hub; customZoom=2.65f; return Shot.Hub;
            }

            // 2. Center Frontline early cut (>= 0.20f / 1.6s OR 2v2 "争夺中")
            if(centerZone!=null)
            {
                float cp=TableField.Progress(centerZone);
                bool freshCapture=cp>=1f && TableField.Progress(Visible(previous,centerZone.id,side)??centerZone)<1f;
                if((!IsCaptured(centerZone) && (cp>=.20f || IsContested(centerZone))) || freshCapture)
                {
                    a=centerZone; customZoom=3.15f; return Shot.Front;
                }
            }

            // 3. Dual Flank Waves (West x=35..39 & East x=56..60)
            if(westWing!=null || eastWing!=null)
            {
                float wp=westWing!=null && !IsCaptured(westWing)?TableField.Progress(westWing):0f;
                float ep=eastWing!=null && !IsCaptured(eastWing)?TableField.Progress(eastWing):0f;
                bool wActive=westWing!=null && !IsCaptured(westWing) && (wp>=.15f || IsContested(westWing));
                bool eActive=eastWing!=null && !IsCaptured(eastWing) && (ep>=.15f || IsContested(eastWing));

                // If one wing reaches critical >= 0.20f / contested while the other is quiet/captured, push to 2.75x..3.15x!
                if(wActive && !eActive)
                {
                    a=westWing;
                    customZoom=(wp>=.20f || IsContested(westWing))?3.15f:2.75f;
                    return (wp>=.20f || IsContested(westWing))?Shot.Front:Shot.Wings;
                }
                if(eActive && !wActive)
                {
                    a=eastWing;
                    customZoom=(ep>=.20f || IsContested(eastWing))?3.15f:2.75f;
                    return (ep>=.20f || IsContested(eastWing))?Shot.Front:Shot.Wings;
                }
                if(wActive && eActive)
                {
                    a=westWing; b=eastWing; customZoom=2.05f; return Shot.Wings;
                }
            }

            // 4. Newly Added Frontline Tactical Close-ups: 37.5pt Secret Decode & Engineer Cantilever Bridge Construction
            if(decoding!=null) { a=decoding; customZoom=2.95f; return Shot.Delivery; }
            if(bridgeBuilder!=null) { a=bridgeBuilder; customZoom=2.85f; return Shot.Crossing; }

            var focus=Visible(f,f.eventFocusId,side);
            if(previous!=null && focus!=null &&
                (f.scoreHalfPoints[0]!=previous.scoreHalfPoints[0] || f.scoreHalfPoints[1]!=previous.scoreHalfPoints[1]))
            { a=focus; customZoom=2.65f; return Shot.Score; }

            if(crossing!=null) { a=crossing; b=walker; customZoom=2.55f; return Shot.Crossing; }

            if(previous!=null)
            {
                for(int pass=0;pass<2;pass++)
                    foreach(var l in (pass==0?previous:f).links)
                    {
                        if(!l.connected) continue;
                        var x=Visible(f,l.from,side);var y=Visible(f,l.to,side);
                        if(x==null || y==null || Visible(previous,l.from,side)==null || Visible(previous,l.to,side)==null) continue;
                        if(Connected(pass==0?f:previous,l.from,l.to)) continue;
                        a=x;b=y;
                        customZoom=Mathf.Clamp((duel?25f:76f)/(Vector2.Distance(Pos(a),Pos(b))+6f),2.05f,2.65f);
                        return Shot.Link;
                    }
            }
            if(pressure!=null) { a=pressure; customZoom=2.65f; return Shot.Pressure; }
            if(delivery!=null) { a=delivery; customZoom=2.55f; return Shot.Delivery; }

            // 5. Default Stage Cruise: 2.05x Dual-River Tactical Corridor (frames all 4 bridges + West/Center/East zones!)
            customZoom=duel?1.0f:2.05f;
            return Shot.Wide;
        }

        public void Sample(ObserverFrame f,int view,int version,int seekVersion,float now,bool playing,
            bool motion,bool following,ref float zoom,ref Vector2 pan)
        {
            if(!StageMode)
            {
                SampleDefault(f,view,version,seekVersion,now,playing,motion,following,ref zoom,ref pan);
                return;
            }
            SampleStage(f,view,version,seekVersion,now,playing,motion,following,ref zoom,ref pan);
        }

        void SampleDefault(ObserverFrame f,int view,int version,int seekVersion,float now,bool playing,
            bool motion,bool following,ref float zoom,ref Vector2 pan)
        {
            if(!Enabled || following || now<manualUntil) {Taking=false;previous=null;return;}
            bool reset=previous==null || view!=side || source!=version || seek!=seekVersion || f.tick<previous.tick;
            side=view;source=version;seek=seekVersion;
            bool restricted=string.IsNullOrEmpty(f.rulesVersion) || f.rulesVersion=="observer-fixture";
            if(!restricted)
            {
                restricted=true;
                foreach(var e in f.entities)
                    if(e.kind==4 && !string.IsNullOrEmpty(e.activity) && f.Visible(e,view)) {restricted=false;break;}
            }
            bool lost=!reset && (subject>=0 && Visible(f,subject,view)==null || peer>=0 && Visible(f,peer,view)==null);
            if(reset || lost || restricted)
            {
                previous=null;
                regions.Clear();
                Current=Shot.Wide;subject=peer=-1;
                fromPan=toPan=pan=Vector2.zero;fromZoom=toZoom=zoom=1;
                started=lastEvent=reset && f.tick==0?now:now-Dwell;
                Taking=true;
                if(restricted) {previous=f;return;}
            }
            bool end=f.tick>=f.durationTicks || TableField.Outcome(f)>=0;
            if(!playing && !end)
            {
                started+=Time.unscaledDeltaTime;lastEvent+=Time.unscaledDeltaTime;previous=f;
                if(!motion) {zoom=toZoom;pan=toPan;}
                return;
            }
            if(f!=previous || end && Current!=Shot.Finish)
            {
                var shot=ChooseDefault(f,out var a,out var b);
                previous=f;
                bool wide=shot==Shot.Wide || shot==Shot.Finish;
                Vector2 center=new Vector2(f.width*.5f,f.height*.5f);
                Vector2 point=wide?center:b==null?Pos(a):(Pos(a)+Pos(b))*.5f;
                var region=Vector2Int.FloorToInt(point/12);
                bool same=shot==Current && (shot==Shot.Wings || (a?.id??-1)==subject && (b?.id??-1)==peer);
                bool continuation=Current==Shot.Link && (shot==Shot.Score && (a.id==subject || a.id==peer) ||
                    shot==Shot.Pressure && now-started<5);
                if((same && !wide) || continuation) lastEvent=now;
                bool cool=regions.TryGetValue(region,out float until) && until>now;
                if(!continuation && !same && (shot==Shot.Finish || now-started>=Dwell &&
                    (wide?now-lastEvent>=5:!cool || shot==Shot.Wings || shot==Shot.Hub)))
                {
                    if(!wide) regions[region]=now+10;
                    Current=shot;subject=a?.id??-1;peer=b?.id??-1;
                    started=lastEvent=now;fromZoom=zoom;fromPan=pan;
                    toPan=wide || shot==Shot.Wings?Vector2.zero:point-center;
                    toZoom=wide?1:shot==Shot.Wings?1.15f:shot==Shot.Hub?1.8f:shot==Shot.Link?
                        Mathf.Clamp((f.rulesVersion.Contains(RelayDuelDefinition.FeatureSet)?25:76)/(Vector2.Distance(Pos(a),Pos(b))+6),1,2.2f):2.35f;
                }
                else if(!same && !wide && now-lastEvent>=5 && cool && Current!=Shot.Wide)
                {
                    Current=Shot.Wide;subject=peer=-1;started=now;
                    fromZoom=zoom;fromPan=pan;toZoom=1;toPan=Vector2.zero;
                }
            }
            float t=motion && Current!=Shot.Finish?Mathf.SmoothStep(0,1,(now-started)/.72f):1;
            zoom=Mathf.Lerp(fromZoom,toZoom,t);pan=Vector2.Lerp(fromPan,toPan,t);
        }

        void SampleStage(ObserverFrame f,int view,int version,int seekVersion,float now,bool playing,
            bool motion,bool following,ref float zoom,ref Vector2 pan)
        {
            if(!Enabled || following || now<manualUntil) {Taking=false;previous=null;lockedFrontActive=false;return;}
            bool duel=f.rulesVersion!=null && f.rulesVersion.Contains(RelayDuelDefinition.FeatureSet);
            bool reset=previous==null || view!=side || source!=version || seek!=seekVersion || f.tick<previous.tick;
            side=view;source=version;seek=seekVersion;
            bool restricted=string.IsNullOrEmpty(f.rulesVersion) || f.rulesVersion=="observer-fixture";
            if(!restricted)
            {
                restricted=true;
                foreach(var e in f.entities)
                    if(e.kind==4 && !string.IsNullOrEmpty(e.activity) && f.Visible(e,view)) {restricted=false;break;}
            }
            bool lost=!reset && Current!=Shot.Front && (subject>=0 && Visible(f,subject,view)==null || peer>=0 && Visible(f,peer,view)==null);
            if(reset || lost || restricted)
            {
                previous=null;
                regions.Clear();
                lockedFrontActive=false;
                holdUntil=0;
                Current=Shot.Wide;subject=peer=-1;
                float initZoom=(!duel && !restricted && f.tick>=30)?2.05f:1.0f;
                fromPan=toPan=pan=Vector2.zero;
                fromZoom=toZoom=zoom=initZoom;
                started=lastEvent=reset && f.tick==0?now:now-Dwell;
                Taking=true;
                if(restricted) {previous=f;return;}
            }
            bool end=f.tick>=f.durationTicks || TableField.Outcome(f)>=0;
            if(!playing && !end)
            {
                // Pure-function pause hold: shift timestamps identically by delta so (now - started) is constant -> 0 GPU redraw!
                float dt=Time.unscaledDeltaTime;
                started+=dt;lastEvent+=dt;
                if(holdUntil>0) holdUntil+=dt;
                previous=f;
                if(!motion) {zoom=toZoom;pan=toPan;}
                return;
            }
            if(f!=previous || end && Current!=Shot.Finish)
            {
                // Check if a locked frontline shot just resolved (captured or interrupted) -> freeze for 1.1s!
                if(Current==Shot.Front && lockedFrontActive && !end)
                {
                    var lockedZone=Visible(f,subject,view);
                    bool stillCharging=lockedZone!=null && !IsCaptured(lockedZone) && (TableField.Progress(lockedZone)>=.15f || IsContested(lockedZone));
                    if(!stillCharging)
                    {
                        lockedFrontActive=false;
                        holdUntil=now+1.1f;
                    }
                }

                if(now<holdUntil && !end)
                {
                    previous=f;
                }
                else
                {
                    var shot=ChooseStage(f,out var a,out var b,out float targetZoom);
                    previous=f;
                    bool wide=shot==Shot.Wide || shot==Shot.Finish;
                    Vector2 center=new Vector2(f.width*.5f,f.height*.5f);
                    Vector2 point=wide?center:b==null?Pos(a):(Pos(a)+Pos(b))*.5f;
                    var region=Vector2Int.FloorToInt(point/12);
                    bool same=shot==Current && ((a?.id??-1)==subject && (b?.id??-1)==peer) && Mathf.Abs(targetZoom-toZoom)<.05f;

                    // Hard lock while Shot.Front is actively charging or contested: never cut away to minor events!
                    bool frontLocked=Current==Shot.Front && lockedFrontActive && shot!=Shot.Finish;
                    if(frontLocked && shot==Shot.Front && (a?.id??-1)==subject) lastEvent=now;

                    bool cool=regions.TryGetValue(region,out float until) && until>now;
                    bool urgentPreempt=shot==Shot.Finish || shot==Shot.Front ||
                        (Current==Shot.Wide && f.tick>=30 && Mathf.Abs(toZoom-1f)<.05f && shot==Shot.Wide && targetZoom>1.5f);

                    if(!frontLocked && !same && (urgentPreempt || now-started>=Dwell &&
                        (wide?now-lastEvent>=3.5f:!cool || shot==Shot.Wings || shot==Shot.Hub)))
                    {
                        if(!wide && shot!=Shot.Front) regions[region]=now+8f;
                        Current=shot;subject=a?.id??-1;peer=b?.id??-1;
                        lockedFrontActive=shot==Shot.Front;
                        started=lastEvent=now;
                        fromZoom=zoom;fromPan=pan;
                        toPan=(wide || (shot==Shot.Wings && b!=null))?Vector2.zero:point-center;
                        toZoom=shot==Shot.Finish?1.0f:targetZoom;
                    }
                    else if(!frontLocked && !same && !wide && now-lastEvent>=4.5f && cool && Current!=Shot.Wide)
                    {
                        Current=Shot.Wide;subject=peer=-1;lockedFrontActive=false;started=now;
                        fromZoom=zoom;fromPan=pan;
                        toZoom=duel?1.0f:2.05f;toPan=Vector2.zero;
                    }
                }
            }
            float u=motion && Current!=Shot.Finish?Quintic((now-started)/.82f):1f;
            zoom=Mathf.Lerp(fromZoom,toZoom,u);
            pan=Vector2.Lerp(fromPan,toPan,u);
        }
    }
}
