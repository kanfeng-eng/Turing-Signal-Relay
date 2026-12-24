Shader "RelayDiorama/Wire"
{
    Properties { _Tint ("Tint", Color) = (1,1,1,1) _Sweep ("Signal head", Float) = -1 _Dash ("Gap count", Float)=0 _Twin ("Paired strands", Float)=0 }
    SubShader
    {
        Tags {"Queue"="Transparent" "RenderType"="Transparent"}
        Pass
        {
            Blend SrcAlpha OneMinusSrcAlpha
            ZWrite Off Cull Off
            CGPROGRAM
            #pragma vertex vert
            #pragma fragment frag
            #include "UnityCG.cginc"
            float4 _Tint; float _Sweep, _Dash, _Twin;
            struct v2f {float4 pos:SV_POSITION; float2 uv:TEXCOORD0;};
            v2f vert(appdata_base v) {v2f o; o.pos=UnityObjectToClipPos(v.vertex); o.uv=v.texcoord.xy; return o;}
            float4 frag(v2f i):SV_Target
            {
                if(_Dash>0) clip(.63-frac(i.uv.x*_Dash));
                float a=abs(i.uv.y-.5)*2;
                if(_Twin>.5) a=abs(a-.65)*2.88;
                float energy=1.-smoothstep(.012,.12,abs(_Sweep-i.uv.x));
                float3 color=lerp(_Tint.rgb*.78,_Tint.rgb*1.18,1.-a);
                return float4(lerp(color,float3(1,.985,.73),energy),_Tint.a*(1.-smoothstep(.68,1.,a)));
            }
            ENDCG
        }
    }
}
