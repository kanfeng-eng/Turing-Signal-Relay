Shader "Relay/EstuaryPalette" {
    SubShader {
        Tags { "Queue"="Geometry" "RenderType"="Opaque" }
        Pass {
            Cull Off ZWrite On
            CGPROGRAM
            #pragma vertex vert
            #pragma fragment frag
            #pragma target 2.0
            #include "UnityCG.cginc"
            struct app { float4 vertex:POSITION; fixed4 color:COLOR; float2 uv:TEXCOORD0; };
            struct io {
                float4 pos:SV_POSITION; fixed4 color:COLOR; float3 localPos:TEXCOORD0;
                float2 styleAndEdge:TEXCOORD1; float4 screenPos:TEXCOORD2;
            };
            io vert(app i) {
                io o; o.pos=UnityObjectToClipPos(i.vertex); o.color=i.color; o.localPos=i.vertex.xyz;
                o.styleAndEdge=i.uv; o.screenPos=ComputeScreenPos(o.pos); return o;
            }
            // A shared sky function makes the water perimeter and sky plate meet at the
            // same exact screen colour, independently of camera framing or render-target flip.
            fixed3 SkyColor(float2 p) {
                    float h=saturate(p.y);
                    fixed3 sky=lerp(fixed3(.93,.82,.65),fixed3(.46,.68,.72),smoothstep(.23,1.,h));
                    float2 sun=(p-float2(.72,.80))*float2(1.7,1.);
                    sky+=fixed3(.10,.075,.025)*exp(-dot(sun,sun)*30.);
                    sky=lerp(sky,fixed3(.99,.90,.70),1.-smoothstep(.032,.035,length(sun)));
                    float cloud=p.y+.017*sin(9.*p.x)+.008*sin(29.*p.x);
                    float haze=.11*exp(-abs(cloud-.75)*100.)+.08*exp(-abs(cloud-.68)*80.);
                    sky=lerp(sky,fixed3(1.,.94,.80),haze);
                    float far=.50+.075*sin(9.*p.x+.7)+.031*sin(24.*p.x)+.02*sin(39.*p.x);
                    float near=.32+.10*sin(8.*p.x+2.)+.026*sin(31.*p.x);
                    sky=lerp(sky,fixed3(.61,.69,.67),1.-smoothstep(far-.008,far+.008,h));
                    sky=lerp(sky,fixed3(.45,.61,.61),1.-smoothstep(near-.008,near+.008,h));
                    return sky;
            }
            fixed4 frag(io i):SV_Target {
                float2 screenUV=i.screenPos.xy/i.screenPos.w;
                if(i.styleAndEdge.x>1.5) return fixed4(SkyColor(screenUV),1);
                fixed3 c=i.color.rgb;
                if(i.styleAndEdge.x>.5) {
                    float2 p=i.localPos.xz; float t=_Time.y*.39;
                    float wave=sin(p.x*.8+p.y*2.6+t+.8*sin(p.x*.56-p.y*.45));
                    float patch=.5+.5*sin(p.x*.37+p.y*.21-t*.23);
                    c+=fixed3(.105,.11,.085)*smoothstep(.81,1.,wave)*pow(patch,3.);
                    // The outermost strip is indistinguishable from the sky. No alpha
                    // sorting, extra meshes, draw calls or gameplay changes are needed.
                    float edge=i.styleAndEdge.y;
                    if(edge>.52) c=lerp(c,SkyColor(screenUV),smoothstep(.52,.98,edge));
                }
                return fixed4(c,1);
            }
            ENDCG
        }
    }
    Fallback Off
}
