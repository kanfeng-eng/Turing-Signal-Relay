using System;
using UnityEngine;
using static TuringSignalRelay.BenchMesh;

namespace TuringSignalRelay
{
    // One 50 mm figurine at 1:35. Rigid articulated parts keep the field radio and hands on their sockets.
    internal sealed class Signalman
    {
        readonly Color coat=C(0x556959), cloth=C(0x798065), shade=C(0x344b44), leather=C(0x633e2c), boot=C(0x392e29),
            brass=C(0xdba55b), skin=C(0xe8b488), red=C(0xc84b31), dark=C(0x253837), enamel=C(0x35534e), cream=C(0xeee1bf);
        readonly Transform root, torso, head, dial, tip;
        readonly Transform[,] joints = new Transform[2,6];
        readonly Animation animation;
        readonly Material paint;
        readonly bool low;
        public int Triangles {get; private set;}
        public Transform Root => root;
        public Vector3 Tip => tip.position;
        public AnimationClip Clip {get; private set;}
        public string Pose {get; private set;}

        Transform Part(string name, Transform parent, Action<BenchMesh> build)
        {
            var mesh = new BenchMesh();
            build(mesh);
            Triangles += mesh.Triangles;
            return mesh.Bake(parent, name, paint).transform;
        }

        public Signalman(Transform parent, Material material, bool coarse)
        {
            low = coarse;
            paint = material;
            root = new GameObject(low ? "Signalman LOD1" : "Signalman LOD0").transform;
            root.SetParent(parent,false);
            root.gameObject.layer=parent.gameObject.layer;
            torso=Part("Jacket",root,Body);
            head=Part("Headset",torso,Head);
            head.localPosition=V(0,.575f,.025f);
            tip=Part("AntennaTip",torso,m=>m.Oval(Vector3.zero,V(.026f,.038f,.026f),C(0xfff9d9),low?4:7,low?2:3,6));
            tip.localPosition=V(-.21f,1.08f,-.318f);
            dial=Part("Tuning wheel",torso,m=>{
                m.Rod(V(0,0,0), V(-.036f,0,0),.035f,brass,low?4:8,1);
                if(!low) m.Box(V(-.037f,.012f,0),V(.006f,.027f,.007f),cream,2);
            });
            dial.localPosition=V(-.183f,.265f,-.213f);
            for(int k=0;k<2;k++)
            {
                int side=k==0?-1:1;
                string prefix=side==1?"Right ":"Left ";
                joints[k,0]=Limb(prefix+"thigh",.106f,.085f,coat);
                joints[k,1]=Limb(prefix+"shin",.084f,.061f,cloth);
                joints[k,2]=Part(prefix+"boot",root,m=>{
                    m.Box(V(0,-.028f,.028f),V(.13f,.082f,.221f),boot,2);
                    if(!low)
                    {
                        m.Box(V(0,-.069f,.03f),V(.135f,.026f,.23f),dark,2);
                        m.Rod(V(0,-.012f,0),V(0,.074f,0),.073f,leather,7,2,.067f);
                        m.Box(V(0,.031f,.069f),V(.068f,.025f,.01f),brass,1);
                    }
                });
                joints[k,3]=Limb(prefix+"sleeve",.084f,.07f,side==1?cloth:coat,true);
                joints[k,4]=Limb(prefix+"cuff",.073f,.054f,coat);
                joints[k,5]=Part(prefix+"hand",root,m=>{
                    m.Oval(Vector3.zero,V(.054f,.065f,.056f),skin,low?4:6,low?2:3,2);
                    if(!low)
                    {
                        m.Oval(V(-side*.042f,.022f,.015f),V(.021f,.031f,.031f),skin,5,3,2);
                        for(int j=0;j<3;j++) m.Rod(V(-.028f,.018f-j*.02f,.045f),V(.028f,.018f-j*.02f,.045f),.011f,skin,4,2);
                    }
                });
            }
            // Legacy is sampled explicitly. No animator state, root motion or free-running clocks.
            animation = root.gameObject.AddComponent<Animation>();
            Clip = new AnimationClip { legacy=true, name="Listen", wrapMode=WrapMode.Loop };
            Clip.SetCurve("Jacket/Headset",typeof(Transform),"localEulerAngles.y",
                new AnimationCurve(new Keyframe(0,-7),new Keyframe(1.25f,-21),new Keyframe(2.6f,7),new Keyframe(4,-7)));
            animation.playAutomatically=false;
            animation.AddClip(Clip,"Listen");
            animation.Play("Listen");
            animation["Listen"].speed=0;
        }

        Transform Limb(string name, float a, float b, Color c, bool band=false)
        {
            return Part(name,root,m=>{
                m.Rod(Vector3.zero,Vector3.up,a,c,low?5:8,0,b);
                if(!low)
                {
                    m.Rod(Vector3.up*.8f,Vector3.up*.95f,b*1.11f,band?red:shade,7,0,b*1.07f);
                    m.Oval(Vector3.up,V(b,b*3,b),c,6,3,0);
                }
            });
        }

        void Body(BenchMesh m)
        {
            m.Oval(V(0,.205f,0),V(.207f,.304f,.142f),coat,low?6:9,low?3:5);
            m.Rod(V(0,.046f,0),V(0,.108f,0),.184f,leather,low?6:9,2);
            m.Rod(V(0,.408f,0),V(0,.493f,0),.139f,red,low?6:9,0,.107f);
            m.Box(V(0,.263f,-.185f),V(.356f,.406f,.194f),leather,3);
            m.Box(V(0,.275f,-.289f),V(.303f,.336f,.029f),enamel,2);
            m.Box(V(0,.436f,-.2f),V(.353f,.053f,.207f),cloth);
            m.Rod(V(-.13f,.43f,-.23f),V(-.144f,.78f,-.247f),.011f,brass,low?4:6,1,.008f);
            m.Rod(V(-.144f,.78f,-.247f),V(-.21f,1.08f,-.318f),.008f,dark,low?4:6,1,.005f);
            if(low) return;
            m.Box(V(0,.46f,-.2f),V(.32f,.026f,.17f),C(0x987249),3);
            m.Rod(V(.113f,.45f,-.21f),V(.113f,.49f,-.21f),.034f,brass,7,1);
            m.Box(V(0,.153f,-.333f),V(.028f,.113f,.009f),red,2);
            m.Box(V(-.18f,.362f,-.192f),V(.014f,.044f,.162f),brass,1);
            m.Box(V(-.181f,.193f,-.166f),V(.016f,.055f,.07f),red,2);
            m.Box(V(0,.345f,-.314f),V(.185f,.082f,.018f),brass,1);
            m.Box(V(0,.345f,-.325f),V(.153f,.059f,.011f),cream,2);
            m.Box(V(.012f,.345f,-.334f),V(.008f,.046f,.005f),red,2);
            for(int j=-3;j<=3;j++)
                m.Box(V(j*.02f,.36f,-.334f),V(.005f,.013f,.005f),dark,2);
            for(int i=0;i<4;i++) m.Box(V(-.059f,.153f+i*.03f,-.312f),V(.124f,.013f,.016f),dark,2);
            for(int side=-1;side<=1;side+=2)
            {
                m.Box(V(side*.16f,.26f,-.301f),V(.027f,.4f,.026f),C(0xbc7544),3);
                m.Box(V(side*.111f,.25f,.102f),V(.036f,.332f,.049f),leather,2);
                m.Beam(V(side*.11f,.415f,.1f),V(side*.133f,.43f,-.18f),.045f,.034f,leather,2);
                m.Box(V(side*.159f,.117f,0),V(.102f,.107f,.138f),leather,2);
                m.Box(V(side*.186f,.136f,.006f),V(.064f,.025f,.081f),brass,1);
                for(int y=0;y<=1;y++) m.Box(V(side*.15f,.095f+y*.33f,-.305f),V(.058f,.049f,.027f),brass,1);
            }
            m.Rod(V(.074f,.193f,-.292f),V(.074f,.193f,-.343f),.055f,brass,10,1);
            m.Rod(V(.074f,.193f,-.343f),V(.074f,.193f,-.348f),.039f,dark,8,2);
            m.Rod(V(-.13f,.44f,-.23f),V(-.13f,.503f,-.23f),.028f,brass,7,1);
            m.Box(V(0,.077f,.181f),V(.076f,.057f,.02f),brass,1);
        }

        void Head(BenchMesh m)
        {
            m.Oval(V(0,.009f,0),V(.155f,.18f,.155f),skin,low?7:11,low?4:6,2);
            m.Oval(V(0,.053f,-.052f),V(.162f,.15f,.136f),boot,low?6:9,low?3:4,2);
            m.Rod(V(0,.11f,0),V(0,.183f,-.005f),.188f,coat,low?7:12,0,.169f);
            m.Oval(V(0,.175f,-.013f),V(.185f,.068f,.179f),cloth,low?6:10,low?3:4);
            m.Oval(V(0,.114f,.145f),V(.157f,.023f,.095f),coat,low?6:9,low?2:3);
            for(int s=-1;s<=1;s+=2)
            {
                m.Rod(V(.132f*s,.022f,0),V(.194f*s,.022f,0),.078f,dark,low?6:9,2);
                if(low) continue;
                m.Rod(V(.19f*s,.022f,0),V(.207f*s,.022f,0),.058f,brass,9,1);
                m.Rod(V(.205f*s,.022f,0),V(.212f*s,.022f,0),.039f,enamel,7,2);
                m.Beam(V(.176f*s,.043f,0),V(.167f*s,.19f,0),.023f,.034f,boot,2);
                m.Beam(V(.167f*s,.19f,0),V(.057f*s,.245f,0),.023f,.034f,boot,2);
                m.Oval(V(s*.069f,.024f,.14f),V(.016f,.023f,.012f),boot,5,3,2);
                m.Beam(V(s*.042f,.064f,.151f),V(s*.094f,.071f,.132f),.012f,.012f,leather,2);
            }
            if(!low)
            {
                m.Beam(V(-.059f,.245f,0),V(.059f,.245f,0),.023f,.034f,boot,2);
                m.Oval(V(0,-.014f,.156f),V(.029f,.031f,.025f),skin,6,3,2);
                m.Box(V(0,.157f,.176f),V(.056f,.041f,.013f),red,2);
                m.Beam(V(-.035f,-.072f,.143f),V(.035f,-.072f,.143f),.006f,.006f,leather,2);
            }
        }

        static void Bone(Transform joint, Vector3 from, Vector3 to)
        {
            var v = to-from;
            joint.localPosition=from;
            joint.localRotation=Quaternion.FromToRotation(Vector3.up,v);
            joint.localScale=V(1,v.magnitude,1);
        }

        static Vector3 Bend(Vector3 a, Vector3 b, Vector3 pole, float half)
        {
            Vector3 axis = b-a;
            return (a+b)*.5f + Vector3.ProjectOnPlane(pole,axis).normalized *
                Mathf.Sqrt(Mathf.Max(.0001f,half*half-axis.sqrMagnitude*.25f));
        }

        public void Sample(float ticks, Vector3 p, float heading, float travel, bool walking, float setup, float suppressed, bool motion)
        {
            root.localPosition=p;
            root.localRotation=Quaternion.Euler(0,heading,0);
            float t=motion?ticks*.1f:0;
            float phase=travel/.82f;
            float kneel=setup<0?0:Mathf.SmoothStep(0,1,Mathf.Clamp01(Mathf.Min(setup,1-setup)*4.8f));
            Pose=suppressed>0?"Protect":setup>=0?"Tune":walking?"Walk":"Listen";
            head.localRotation=Quaternion.identity;
            if (!animation.IsPlaying("Listen")) animation.Play("Listen");
            animation["Listen"].speed=0;
            animation["Listen"].time=t%4;
            animation.Sample();
            float swing=walking?Mathf.Sin(phase*2*Mathf.PI):0;
            float pelvis=.568f-.262f*kneel-(walking?.033f*Mathf.Abs(swing):0)-suppressed*.065f;
            torso.localPosition=V(0,pelvis,0);
            torso.localRotation=Quaternion.Euler(4+18*kneel+22*suppressed,7*swing-9*kneel,0);
            head.localRotation=head.localRotation*Quaternion.Euler(4*Mathf.Sin(t*2)+13*suppressed,12*kneel,0);
            dial.localRotation=Quaternion.Euler(110*Mathf.Sin(t*7)*kneel,0,0);
            for(int k=0;k<2;k++)
            {
                int s=k==0?-1:1;
                float u=Mathf.Repeat(phase+k*.5f,1);
                float f=u<.5f?.205f-u*.82f:Mathf.SmoothStep(-.205f,.205f,(u-.5f)*2);
                float lift=u<.5f?0:.114f*Mathf.Sin((u-.5f)*Mathf.PI*2);
                Vector3 hip=V(.095f*s,pelvis,0);
                Vector3 foot=V(.1f*s,.082f+(walking?lift:0),walking?f:.047f*s);
                foot=Vector3.Lerp(foot,V(s*.108f,.082f,k==1?.317f:-.35f),kneel);
                var knee=Bend(hip,foot,Vector3.forward,.275f);
                if(k==0) knee=Vector3.Lerp(knee,V(-.11f,.084f,-.066f),kneel);
                Bone(joints[k,0],hip,knee); Bone(joints[k,1],knee,foot);
                joints[k,2].localPosition=foot;
                Vector3 Local(Vector3 a) => torso.localPosition+torso.localRotation*a;
                Vector3 shoulder=Local(V(s*.183f,.352f,0));
                Vector3 ear=Local(head.localPosition+head.localRotation*V(s*.225f,.024f,.016f));
                Vector3 hand=walking?Local(V(s*.222f,.012f,-s*.17f*swing+.04f)):
                    k==0?ear:Local(V(.225f,.068f,.14f));
                hand=Vector3.Lerp(hand,k==0?Local(dial.localPosition+V(-.072f,.021f*Mathf.Cos(t*7),.014f)):ear,kneel);
                hand=Vector3.Lerp(hand,ear,suppressed);
                var elbow=Bend(shoulder,hand,V(s*.9f,-1,-.5f),.218f);
                Bone(joints[k,3],shoulder,elbow); Bone(joints[k,4],elbow,hand);
                joints[k,5].localPosition=hand;
                joints[k,5].localRotation=Quaternion.Euler(18,0,s*24+55*kneel*Mathf.Sin(t*7));
            }
        }
    }
}
