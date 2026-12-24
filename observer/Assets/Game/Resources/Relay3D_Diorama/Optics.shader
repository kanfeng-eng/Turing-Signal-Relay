Shader "RelayDiorama/Optics"
{
    Properties { _MainTex ("Scene", 2D) = "white" {} _Macro ("Close", Float)=0 }
    SubShader
    {
        Cull Off ZWrite Off ZTest Always
        Pass
        {
            CGPROGRAM
            #pragma vertex vert_img
            #pragma fragment frag
            #pragma target 3.0
            #include "UnityCG.cginc"
            sampler2D _MainTex;
            float4 _MainTex_TexelSize;
            UNITY_DECLARE_DEPTH_TEXTURE(_CameraDepthTexture);
            float _Macro;
            fixed4 frag(v2f_img i):SV_Target
            {
                float2 uv=i.uv, depthUV=uv;
                #if UNITY_UV_STARTS_AT_TOP
                    if(_MainTex_TexelSize.y<0) depthUV.y=1.-depthUV.y;
                #endif
                float d=SAMPLE_DEPTH_TEXTURE(_CameraDepthTexture,depthUV);
                #if defined(UNITY_REVERSED_Z)
                    d=1.-d;
                #endif
                float z=lerp(_ProjectionParams.y,_ProjectionParams.z,d)-22;
                float defocus=smoothstep(.49,3.6,abs(z))*_Macro;
                float2 radius=abs(_MainTex_TexelSize.xy)*defocus*5.8;
                float3 col=tex2D(_MainTex,uv).rgb;
                if(defocus>.025)
                {
                    float2 p=float2(.0,.28);
                    [unroll] for(int k=0;k<15;k++)
                    {
                        p=mul(float2x2(-.7374,-.6755,.6755,-.7374),p);
                        col+=tex2D(_MainTex,uv+radius*p*(1.+.18*k)).rgb;
                    }
                    col/=16.;
                }
                float air=smoothstep(1.2,6,z)*lerp(.055,.24,_Macro);
                col=lerp(col,float3(.94,.89,.76),air);
                float2 edge=uv-.5;
                col*=1.07-.25*dot(edge,edge);
                col=col*float3(1.01,1.0,.98)+float3(.018,.014,.01);
                return float4(col,1);
            }
            ENDCG
        }
    }
}
