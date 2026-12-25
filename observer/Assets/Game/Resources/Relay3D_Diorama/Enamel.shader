Shader "RelayDiorama/Enamel"
{
    Properties { _MainTex ("Workshop atlas (albedo grain / perceptual roughness)", 2D) = "white" {} }
    SubShader
    {
        Tags {"RenderType"="Opaque" "Queue"="Geometry"}
        Pass
        {
            Tags {"LightMode"="ForwardBase"}
            Cull Off
            CGPROGRAM
            #pragma vertex vert
            #pragma fragment frag
            #pragma target 3.0
            #pragma multi_compile_fwdbase nolightmap nodynlightmap nodirlightmap novertexlight
            #include "UnityCG.cginc"
            #include "AutoLight.cginc"
            sampler2D _MainTex;
            float _ReelTime, _RiverPulse, _FullField, _FacilityBoost, _StormWeight, _InterfWeight;
            struct app {float4 vertex:POSITION; float3 normal:NORMAL; float4 color:COLOR; float2 uv:TEXCOORD0; float3 offset:TEXCOORD1;};
            struct vary {float4 pos:SV_POSITION; float4 color:COLOR; float3 normal:TEXCOORD0; float3 world:TEXCOORD1;
                         float3 surface:TEXCOORD2; float edge:TEXCOORD4; SHADOW_COORDS(3)};
            vary vert(app v)
            {
                vary o;
                v.vertex.xyz+=v.offset*_FacilityBoost;
                // Only foliage and reeds flex. The replay supplies the sole clock, including during seeks.
                if(v.uv.x==8. || v.uv.x==13.)
                {
                    float2 root=v.vertex.xz;
                    float sway=1.+1.4*_StormWeight;
                    float rate=1.+.45*_StormWeight;
                    float wind=sin(_ReelTime*1.67*rate+dot(root,float2(.56,.43)))+.31*sin(_ReelTime*2.31*rate+root.x);
                    float bend=v.uv.x==13.?saturate(v.vertex.y*3.4):saturate(v.vertex.y*.86);
                    v.vertex.xz+=float2(.031,.009)*sway*wind*bend*bend;
                }
                o.pos=UnityObjectToClipPos(v.vertex);
                o.world=mul(unity_ObjectToWorld,v.vertex).xyz;
                o.normal=UnityObjectToWorldNormal(v.normal);
                float3 an=abs(v.normal);
                float2 plane = an.y>max(an.x,an.z) ? v.vertex.xz : (an.z>an.x ? v.vertex.xy : v.vertex.zy);
                o.surface=float3(plane,v.uv.x);
                o.color=v.color;
                o.edge=v.uv.y;
                TRANSFER_SHADOW(o)
                return o;
            }
            float4 frag(vary i, float face:VFACE):SV_Target
            {
                float f=floor(i.surface.z+.5);
                float kind=f;
                if(kind>=8.) f=kind==11. || kind==12.?5.:kind==8. || kind==13. || kind>=14.?4.:7.;
                float3 n=normalize(i.normal)*sign(face);
                float3 v=normalize(UNITY_MATRIX_V[2].xyz);
                if(dot(n,v)<0) n=-n;
                float3 l=normalize(float3(-.56,.616,.555));
                float2 uv=i.surface.xy;
                float2 tile=float2(fmod(f,4.),floor(f*.25));
                float2 repeatUV=uv*(f<2.5 ? 2.9 : .58);
                float2 aUV=(tile+.012+frac(repeatUV)*.976)*float2(.25,.5);
                float4 grain=tex2Dgrad(_MainTex,aUV,ddx(repeatUV)*float2(.25,.5),ddy(repeatUV)*float2(.25,.5));
                if(i.world.y<-.955 && kind==7)
                {
                    if(_FullField>0)
                    {
                        float2 rim=abs(uv-48.)-_FullField;
                        float falloff=length(max(rim+float2(-.6,.6),0.));
                        float ao=.18*exp(-falloff*.51)+.12*exp(-falloff*1.53);
                        float3 desk=float3(.902,.875,.828)-ao+.04*(grain.r-.9);
                        desk=lerp(desk,float3(.765,.798,.828)-ao*.85+.04*(grain.r-.9),_StormWeight*.68);
                        desk=lerp(desk,float3(.852,.822,.836)-ao*.92+.04*(grain.r-.9),_InterfWeight*.34);
                        return float4(desk,1);
                    }
                    float paper=.039*(grain.r-.89)+.034*cos(length(i.world.xz)*.24);
                    return float4(float3(.862,.837,.789)+paper,1);
                }
                float3 base=i.color.rgb*lerp(float3(.89,.89,.89),grain.rgb,f==7?.42:.84)*1.12;
                float rough=clamp(grain.a,.16,.97);
                if (_FullField>0 && (kind==4 || kind>=14.))
                {
                    float2 q=uv*.59;
                    float swale=sin(q.x+cos(q.y*.7))*cos(q.y*.77+sin(q.x*.57));
                    float stipple=sin(q.x*3.17+sin(q.y*4.3))*sin(q.y*3.81+cos(q.x*2.3));
                    base*=1.+.073*swale+.034*stipple;
                    if(kind>=14.)
                    {
                        float edge=min(i.edge,i.color.a*255.-i.edge);
                        if(kind==15. || kind==17.) edge=min(edge,frac(uv.y));
                        if(kind>=16.) edge=min(edge,1.-frac(uv.y));
                        float broken=.079*sin(uv.x*8.3+uv.y*6.1)+.058*sin(uv.y*14.7-uv.x*17.3)+.072*stipple;
                        base=lerp(float3(.719,.598,.347),base,smoothstep(-.085,.246,edge+broken));
                    }
                    else if(_FullField<25. && i.world.y<-.024)
                    {
                        // The duel island has no interior grass cells. The wash is flat pigment on the legal road.
                        float2 d=abs(uv-48.);
                        float shore=16.-max(d.x,d.y);
                        float wash=sin(uv.x*.43+sin(uv.y*.66))+cos(uv.y*.47+sin(uv.x*.71));
                        float height=shore+.58*wash+.29*swale+.11*stipple;
                        float chalk=1.-smoothstep(.006,.036,abs(frac(height*.71)-.5));
                        base=lerp(base,float3(.38,.51,.36),.26*smoothstep(.18,1.89,wash));
                        base=lerp(base,float3(.81,.718,.486),.55*(1.-smoothstep(-.23,1.18,height)));
                        base+=.029*chalk*(1.-smoothstep(1.,6.,shore));
                    }
                    else if(i.world.y<-.024)
                    {
                        float2 lane=abs(frac(uv)-.5);
                        float sand=sin(uv.x*4.7+sin(uv.y*5.1))*cos(uv.y*7.6+sin(uv.x*7.));
                        float verge=smoothstep(.365,.505,max(lane.x,lane.y)+sand*.047);
                        base*=.985+.04*stipple+.022*sand;
                        base=lerp(base,float3(.59,.56,.33),verge*(.23+.16*sand));
                    }
                }
                if (f==5)
                {
                    float2 p=_FullField>0?uv:i.world.xz;
                    if(kind>=11.)
                    {
                        float2 coast=abs(p-48.)-16.;
                        float bank=kind==12.?max(coast.x,coast.y):.5-abs(frac(p.y)-.5);
                        float along=kind==12. && coast.x>coast.y?p.y:p.x;
                        float meander=.038*sin(along*3.7+sin(along*5.3))+.021*cos(along*10.2);
                        float shore=bank+meander;
                        float swash=shore-.1-.048*sin(_ReelTime*1.35+along*1.7)-.022*sin(along*7.3-_ReelTime);
                        float foam=1.-smoothstep(.013,.038+fwidth(bank)*.46,abs(swash));
                        float split=smoothstep(-.77,.31,sin(along*3.1+_ReelTime*.49)+.38*sin(along*19.));
                        float shallow=1.-smoothstep(.014,kind==12.?.89:.357,shore);
                        base=lerp(base,float3(.41,.674,.599),shallow);
                        base=lerp(base,float3(.665,.599,.414),.73*(1.-smoothstep(.0,.079,shore)));
                        base=lerp(base,float3(.932,.922,.786),foam*split*.85);
                        float flow=sin(along*6.-_ReelTime*1.68+sin(bank*28.+_ReelTime)*1.84);
                        base+=smoothstep(.93,1.,flow)*.052;
                    }
                    float wClock=_ReelTime*(1.+.85*_StormWeight);
                    float rip=sin(p.y*36+sin(p.x*4+wClock)*1.35+wClock*2.2)+.38*sin(p.x*8.-p.y*47+wClock*1.1);
                    n=normalize(n+float3(.043*sin(p.x*7+p.y*31+wClock),0,rip*(.085+.042*_StormWeight)));
                    float travel=exp(-pow(abs(p.x-(_RiverPulse*13.-6.5))*.82,2))*step(0.,_RiverPulse);
                    base+=float3(.13,.42,.315)*travel+float3(.023,.046,.039)*rip*(1.+.35*_StormWeight);
                    base+=smoothstep(1.16-.12*_StormWeight,1.38,rip)*float3(.12,.19,.155);
                }
                if(f==6) return float4(i.color.rgb,1);
                float nl=saturate(dot(n,l)), nv=saturate(dot(n,v));
                float shadow=lerp(.49,1.,SHADOW_ATTENUATION(i));
                float3 h=normalize(v+l);
                float nh=saturate(dot(n,h)), vh=saturate(dot(v,h));
                float a2=pow(rough,4.);
                float den=nh*nh*(a2-1.)+1.;
                float D=a2/(3.14159*den*den+.00001);
                float k=(rough+1.)*(rough+1.)*.125;
                float G=nl/(nl*(1.-k)+k)*nv/(nv*(1.-k)+k);
                float metal=f==1 ? .87 : 0.;
                float3 F0=lerp(.038,base*base,metal);
                float3 F=F0+(1.-F0)*pow(1.-vh,5.);
                float3 spec=D*F*G/(4.*max(nl*nv,.04));
                float3 hemi=lerp(float3(.59,.49,.39),float3(.72,.78,.81),n.y*.5+.5);
                float3 lit=base*(hemi*.84+float3(.68,.586,.45)*nl*shadow);
                lit+=float3(1.,.88,.66)*min(spec*.52,.56)*nl*shadow;
                lit+=base*.32*metal+pow(1.-nv,2)*saturate(dot(n,float3(-.49,.75,-.36)))*float3(.17,.13,.082);
                lit+=base*.045*metal+pow(1.-nv,3)*(.07+.19*metal)*float3(1.,.9,.72);
                if(_FullField>0 && (kind==4. || kind==8. || kind==9. || kind==10. || kind>=14.))
                {
                    float2 p=uv*.106+float2(-.059,.021)*_ReelTime;
                    float cloud=sin(p.x+.69*sin(p.y*1.37))+cos(p.y+.57*cos(p.x*1.64));
                    lit*=1.-.054*smoothstep(-.72,1.49,cloud);
                }
                if(kind==10.)
                {
                    lit=lerp(i.color.rgb,lit,.31);
                    lit=lerp(lit,float3(.64,.70,.75),.42*_StormWeight);
                    lit=lerp(lit,float3(.76,.72,.78),.24*_InterfWeight);
                }
                if(f==5) lit=lerp(lit,float3(.76,.86,.79),.14*pow(1.-nv,2));
                return float4(lit,1);
            }
            ENDCG
        }
        UsePass "Legacy Shaders/VertexLit/SHADOWCASTER"
    }
}
