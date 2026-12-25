using UnityEngine;

namespace TuringSignalRelay
{
    internal sealed class ObserverQuality
    {
        public bool Finals {get; private set;}
        public int Step {get; private set;}
        public bool Soft => Step<2;
        public float Scale => Step==0?1f:.72f;
        float window;
        int frames,slow,fast;

        public void Select(bool finals)
        {
            Finals=finals;
            Step=0;
            window=0; frames=slow=fast=0;
        }

        // Ignore loading, suspended tabs and pauses. Require sustained pressure to step down,
        // and 8 sustained seconds (>52 FPS across four 2s windows) to self-heal upward by one step.
        public bool Measure(float dt,bool running)
        {
            if(!running || dt<=0 || dt>.5f) {window=0;frames=slow=fast=0;return false;}
            window+=dt;frames++;
            if(window<2) return false;
            float fps=frames/window;
            window=0;frames=0;
            if(fps<24f)
            {
                fast=0;
                if(Step>=3) return false;
                slow++;
                if(slow<2) return false;
                Step++;slow=0;return true;
            }
            slow=0;
            if(Step>0 && fps>52f)
            {
                fast++;
                if(fast>=4)
                {
                    Step--;fast=0;return true;
                }
            }
            else fast=0;
            return false;
        }

        public bool Low(float zoom,bool web)
        {
            if(Step>=3) return true;
            if(Finals) return web && zoom<1.5f;
            return zoom<=1.5f || web && zoom<2.8f;
        }
    }
}
