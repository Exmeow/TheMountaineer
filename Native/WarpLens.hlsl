static const float CargoAt = 18.012545, SyncAt = 26.739818, CountAt = 30.012545;
static const float BeatPair = 1.090909, LaunchAt = 35.467091;

float2 WarpTurn(float2 v, float angle) {
    float s, c;
    sincos(angle, s, c);
    return float2(c*v.x-s*v.y, s*v.x+c*v.y);
}
float WarpFocus(float t) { return smoothstep(CargoAt+.2, SyncAt+1.8, t); }
float CountPulse(float t) { return smoothstep(CountAt-.12, CountAt, t)*exp(-frac((t-CountAt)/BeatPair)*5.); }
float LensRadius(float t) { return WarpFocus(t)*(.119+.015*sin(t*2.7))+.031*CountPulse(t); }
float2 WarpStar(float aspect, float t, float2 star) {
    return (star-.5)*float2(aspect,1)*(1.-smoothstep(LaunchAt-.44,LaunchAt,t));
}

float2 LensUV(float2 uv, float aspect, float t, float2 star) {
    float2 scale = float2(aspect,1);
    float2 v = (uv-.5)*scale-WarpStar(aspect,t,star);
    float radius = LensRadius(t);
    float lens = radius*radius/(dot(v,v)+.00045)*exp(-length(v)*1.7);
    return star + WarpTurn(v,.25*lens)*(1.-lens)/scale;
}
