Shader "RelayDiorama/Contact"
{
    SubShader
    {
        Tags { "Queue"="Transparent-10" "RenderType"="Transparent" }
        Pass
        {
            Blend SrcAlpha OneMinusSrcAlpha
            ZWrite Off Cull Off
            CGPROGRAM
            #pragma vertex vert
            #pragma fragment frag
            #include "UnityCG.cginc"
            float _FacilityBoost;
            struct v2f {float4 pos:SV_POSITION; float4 color:COLOR; float2 uv:TEXCOORD0;};
            v2f vert(appdata_full v) {v2f o; v.vertex.xyz+=v.texcoord1.xyz*_FacilityBoost; o.pos=UnityObjectToClipPos(v.vertex); o.uv=v.texcoord.xy; o.color=v.color; return o;}
            float4 frag(v2f i):SV_Target {float r=saturate(1.-dot(i.uv,i.uv));return float4(i.color.rgb,i.color.a*r*r);}
            ENDCG
        }
    }
}
