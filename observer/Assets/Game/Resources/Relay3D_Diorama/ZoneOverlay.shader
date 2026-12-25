Shader "RelayDiorama/ZoneOverlay"
{
    SubShader
    {
        Tags { "Queue"="Transparent-20" "RenderType"="Transparent" }
        Pass
        {
            Blend SrcAlpha OneMinusSrcAlpha
            ZWrite Off Cull Off
            CGPROGRAM
            #pragma vertex vert
            #pragma fragment frag
            #include "UnityCG.cginc"
            struct v2f { float4 pos:SV_POSITION; float4 color:COLOR; float2 uv:TEXCOORD0; };
            v2f vert(appdata_full v) { v2f o; o.pos=UnityObjectToClipPos(v.vertex); o.uv=v.texcoord.xy; o.color=v.color; return o; }
            float4 frag(v2f i):SV_Target
            {
                float2 d=abs(i.uv);
                float edge=max(d.x,d.y);
                float rim=smoothstep(.64,.98,edge);
                float hatch=.5+.5*sin((i.uv.x+i.uv.y)*28.27433);
                float alpha=i.color.a*(.34+.52*rim+.14*hatch*(1.-rim*.5));
                return float4(i.color.rgb*(.94+.12*rim),saturate(alpha));
            }
            ENDCG
        }
    }
}
