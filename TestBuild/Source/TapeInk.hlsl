// fxc /T ps_2_0 /E main /O3 /Fo TapeInk.ps TapeInk.hlsl
// Apply to the 646-unit lyric block before the room's shared glass pass.
sampler2D ink : register(s0);
float drift : register(c0);
float focus : register(c1);
float4 main(float2 uv : TEXCOORD0) : COLOR0 {
    float2 p = uv * 2 - 1;
    float2 q = uv + p * p.yx * p.yx * float2(.0024, .0132);
    q.y += .0036*p.x*p.x;
    // Keep the time-base drift below a fraction of a pixel at normal size.
    float sweep = frac(uv.y * 19 + drift) - .5;
    q.x += (sweep * sweep - .08333) * .0008;
    float2 dx = float2(.00125,0), dy = float2(0,.0031);
    dx *= focus; dy *= focus;
    float4 core = tex2D(ink,q);
    float4 west = tex2D(ink,q-dx), east = tex2D(ink,q+dx);
    float4 vertical = tex2D(ink,q+dy) + tex2D(ink,q-dy);
    float4 signal = core*.29 + vertical*.12 + west*.18 + east*.18;
    // One faint delayed copy and asymmetric warm/cool phosphor falloff.
    signal += tex2D(ink,q-2.7*dx)*.08 + tex2D(ink,q-5*dx)*.03;
    signal.rgb += (west.rgb-east.rgb)*float3(.125,.012,-.105);
    // Shallow luma ripple with the line sweep, with no flicker at rest.
    float band = frac(uv.y*72 + drift);
    signal *= 1 - .052*abs(2*band-1);
    return float4(min(signal.rgb,signal.aaa),signal.a);
}
