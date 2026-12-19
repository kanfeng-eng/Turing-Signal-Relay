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
                float4 pos:SV_POSITION; fixed4 color:COLOR; float2 styleAndEdge:TEXCOORD0;
                float4 screenPos:TEXCOORD1;
            };
            io vert(app i) {
                io o; o.pos=UnityObjectToClipPos(i.vertex); o.color=i.color;
                o.styleAndEdge=i.uv; o.screenPos=ComputeScreenPos(o.pos); return o;
            }
            // A shared sky function makes the mountain perimeter and sky plate meet at the
            // same exact screen colour, independently of camera framing or render-target flip.
            fixed3 SkyColor(float2 p) {
                    float h=saturate(p.y);
                    fixed3 sky=lerp(fixed3(.92,.81,.64),fixed3(.54,.70,.73),smoothstep(.23,1.,h));
                    float2 sun=(p-float2(.72,.80))*float2(1.7,1.);
                    sky+=fixed3(.10,.075,.025)*exp(-dot(sun,sun)*30.);
                    sky=lerp(sky,fixed3(.99,.90,.70),1.-smoothstep(.032,.035,length(sun)));
                    float cloud=p.y+.017*sin(9.*p.x)+.008*sin(29.*p.x);
                    float haze=.11*exp(-abs(cloud-.75)*100.)+.08*exp(-abs(cloud-.68)*80.);
                    sky=lerp(sky,fixed3(1.,.94,.80),haze);
                    float far=.54+.082*sin(9.*p.x+.7)+.040*sin(18.*p.x)+.018*sin(35.*p.x);
                    float near=.43+.095*sin(8.*p.x+2.)+.039*sin(23.*p.x+.9);
                    sky=lerp(sky,fixed3(.65,.73,.71),1.-smoothstep(far-.008,far+.008,h));
                    sky=lerp(sky,fixed3(.51,.64,.63),1.-smoothstep(near-.008,near+.008,h));
                    return sky;
            }
            fixed4 frag(io i):SV_Target {
                float2 screenUV=i.screenPos.xy/i.screenPos.w;
                if(i.styleAndEdge.x>1.5) return fixed4(SkyColor(screenUV),1);
                fixed3 c=i.color.rgb;
                if(i.styleAndEdge.x>.5) {
                    // Mountain-side fog: the far perimeter meets the same colour
                    // as the sky plate. The near/mid terrain is always opaque.
                    float edge=i.styleAndEdge.y;
                    if(edge>.22) c=lerp(c,SkyColor(screenUV),smoothstep(.22,.97,edge));
                }
                return fixed4(c,1);
            }
            ENDCG
        }
    }
    Fallback Off
}
