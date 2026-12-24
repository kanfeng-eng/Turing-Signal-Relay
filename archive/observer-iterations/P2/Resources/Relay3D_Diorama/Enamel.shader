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
            float _ReelTime, _RiverPulse, _FullField;
            struct app {float4 vertex:POSITION; float3 normal:NORMAL; float4 color:COLOR; float2 uv:TEXCOORD0;};
            struct vary {float4 pos:SV_POSITION; float4 color:COLOR; float3 normal:TEXCOORD0; float3 world:TEXCOORD1;
                         float3 surface:TEXCOORD2; SHADOW_COORDS(3)};
            vary vert(app v)
            {
                vary o;
                o.pos=UnityObjectToClipPos(v.vertex);
                o.world=mul(unity_ObjectToWorld,v.vertex).xyz;
                o.normal=UnityObjectToWorldNormal(v.normal);
                float3 an=abs(v.normal);
                float2 plane = an.y>max(an.x,an.z) ? v.vertex.xz : (an.z>an.x ? v.vertex.xy : v.vertex.zy);
                o.surface=float3(plane,v.uv.x);
                o.color=v.color;
                TRANSFER_SHADOW(o)
                return o;
            }
            float4 frag(vary i, float face:VFACE):SV_Target
            {
                float f=floor(i.surface.z+.5);
                float3 n=normalize(i.normal)*sign(face);
                float3 v=normalize(UNITY_MATRIX_V[2].xyz);
                if(dot(n,v)<0) n=-n;
                float3 l=normalize(float3(-.56,.616,.555));
                float2 uv=i.surface.xy;
                float2 tile=float2(fmod(f,4.),floor(f*.25));
                float2 repeatUV=uv*(f<2.5 ? 2.9 : .58);
                float2 aUV=(tile+.012+frac(repeatUV)*.976)*float2(.25,.5);
                float4 grain=tex2Dgrad(_MainTex,aUV,ddx(repeatUV)*float2(.25,.5),ddy(repeatUV)*float2(.25,.5));
                if(i.world.y<-.955 && f==7)
                {
                    if(_FullField>0)
                    {
                        float2 rim=abs(uv-48.)-_FullField;
                        float falloff=length(max(rim+float2(-.6,.6),0.));
                        float ao=.18*exp(-falloff*.51)+.12*exp(-falloff*1.53);
                        return float4(float3(.902,.875,.828)-ao+.04*(grain.r-.9),1);
                    }
                    float paper=.039*(grain.r-.89)+.034*cos(length(i.world.xz)*.24);
                    return float4(float3(.862,.837,.789)+paper,1);
                }
                float3 base=i.color.rgb*lerp(float3(.89,.89,.89),grain.rgb,f==7?.42:.84)*1.12;
                float rough=clamp(grain.a,.16,.97);
                if (_FullField>0 && f==4)
                {
                    float2 q=uv*.59;
                    float swale=sin(q.x+cos(q.y*.7))*cos(q.y*.77+sin(q.x*.57));
                    float stipple=sin(q.x*3.17+sin(q.y*4.3))*sin(q.y*3.81+cos(q.x*2.3));
                    base*=1.+.073*swale+.034*stipple;
                    if(i.world.y<-.024)
                    {
                        float2 lane=abs(frac(uv)-.5);
                        base*=.971+.039*sin(lane.y*16.)*cos(lane.x*14.);
                    }
                }
                if (f==5)
                {
                    float2 p=_FullField>0?uv:i.world.xz;
                    float rip=sin(p.y*36+sin(p.x*4+_ReelTime)*1.35+_ReelTime*2.2)+.38*sin(p.x*8.-p.y*47+_ReelTime*1.1);
                    n=normalize(n+float3(.043*sin(p.x*7+p.y*31+_ReelTime),0,rip*.085));
                    float travel=exp(-pow(abs(p.x-(_RiverPulse*13.-6.5))*.82,2))*step(0.,_RiverPulse);
                    base+=float3(.13,.42,.315)*travel+float3(.023,.046,.039)*rip;
                    base+=smoothstep(1.16,1.38,rip)*float3(.12,.19,.155);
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
                if(f==5) lit=lerp(lit,float3(.76,.86,.79),.14*pow(1.-nv,2));
                return float4(lit,1);
            }
            ENDCG
        }
        UsePass "Legacy Shaders/VertexLit/SHADOWCASTER"
    }
}
