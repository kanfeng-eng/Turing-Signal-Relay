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
        int frames,slow;

        public void Select(bool finals)
        {
            Finals=finals;
            Step=0;
            window=0; frames=slow=0;
        }

        // Ignore loading, suspended tabs and pauses. Require sustained pressure, not one expensive frame.
        public bool Measure(float dt,bool running)
        {
            if(Step>=3) return false;
            if(!running || dt<=0 || dt>.5f) {window=0;frames=slow=0;return false;}
            window+=dt;frames++;
            if(window<2) return false;
            slow=frames/window<24?slow+1:0;
            window=0;frames=0;
            if(slow<2) return false;
            Step++;slow=0;return true;
        }

        public bool Low(float zoom,bool web)
        {
            if(Step>=3) return true;
            if(Finals) return web && zoom<1.5f;
            return zoom<=1.5f || web && zoom<2.8f;
        }
    }
}
