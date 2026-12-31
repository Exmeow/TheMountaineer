#include "PeakEmp.hlsl"
#include "WarpLens.hlsl"

static const float Amber = 44.194364, Dip = 52.921636, Blue = 55.103455;
static const float Drift = 63.830727, Cone = 72.558, Collapse = 81.285273, Vacuum = 90.012545;
static const float SunAt = 92.194364, EarthAt = 96.558, LockAt = 100.921636, Capture = 105.285273;
static const float Fall = 107.467091, Flash = 109.648909, Off = 111.128909;
static const float Px = 1./FilmGrid.y;
static const float3 Ice = float3(.23,1.02,1.48), Gold = float3(1.52,.88,.45);
float S(float a, float b) { return smoothstep(a,b,WarpTime); }
float Bell(float x) { return exp(-x*x); }
float Beat(float seconds) {
    float f = seconds/BeatPair;
    return Bell((frac(f+.5)-.5)*13.)+.58*Bell((frac(f+.25)-.5)*16.);
}
float Hash(float2 p) {
    float3 h = frac(p.xyx*float3(.1031,.103,.0973));
    h += dot(h,h.yzx+33.33);
    return frac((h.x+h.y)*h.z);
}
float Noise(float2 p) {
    float2 i = floor(p), f = frac(p);
    f = f*f*(3.-2.*f);
    return lerp(lerp(Hash(i),Hash(i+float2(1,0)),f.x),lerp(Hash(i+float2(0,1)),Hash(i+1.),f.x),f.y);
}
float Clouds(float2 p) {
    float v = 0., k = .52;
    [unroll] for(int i=0;i<6;i++) {
        v += k*Noise(p);
        p = float2(1.66*p.x-1.21*p.y,1.21*p.x+1.66*p.y)+3.7;
        k *= .49;
    }
    return v;
}
float3 Glint(float2 v, float radius, float3 tint) {
    float scale = max(1.,floor(radius/Px+.5));
    float2 d = floor(abs(v)/Px+.5);
    float r = length(d)/scale;
    float arm = min(d.x,d.y)<.5 ? step(d.x+d.y,scale*3.) : 0.;
    return step(d.x+d.y,scale)*1.35+tint*(.49*arm+.68*floor(7.*exp(-r*.48))/7.+.13*exp(-r*.24));
}
float3 Summit(float2 p) {
    float3 col = 0.;
    float t = WarpTime;
    if(t<CargoAt-.12) return col;
    float2 star = WarpStar(WarpAspect,t,DestinationStar);
    float2 v = p-star;
    float r = length(v), focus = WarpFocus(t), count = CountPulse(t);
    float index = clamp(floor((t-CargoAt+.1)/BeatPair),0.,7.);
    float lag = .58*(1.-smoothstep(CargoAt,SyncAt,CargoAt+index*BeatPair));
    float reply = Beat(t-CargoAt-lag)*S(CargoAt+.45,CargoAt+.57)*(1.-S(SyncAt-.44,SyncAt));
    float edge = r-LensRadius(t), wave = r-.61*frac((t-CargoAt-lag)/BeatPair);
    float rim = .044*Bell(edge*36.)+.38*step(abs(edge),Px*.56)+.13*step(abs(edge-.009),Px*.51);
    col += Ice*focus*(rim*(.22+Clouds(v*11.-t*.23))+exp(-r*4.)*Bell(wave*139.)*.28);
    col += Glint(v,.0016+.004*focus+.004*count,Ice)*(focus*.8+reply+count);
    float2 chest = (CargoUV-.5)*float2(WarpAspect,1), a = p-chest, ray = star-chest;
    r = length(a);
    float charge = S(CargoAt-.12,SyncAt);
    float energy = S(CargoAt-.12,CargoAt)*(.18+Beat(t-CargoAt)*(1.-S(SyncAt-.35,SyncAt)))+.54*S(SyncAt,LaunchAt);
    col += Ice*energy*(.34*exp(-65.*r)+1.25*Bell(160.*r));
    float along = saturate(dot(a,ray)/max(.00001,dot(ray,ray)));
    float2 crossRay = a-ray*along;
    float d = length(crossRay)*sign(crossRay.x), phase = (t-CargoAt)/BeatPair;
    float strand = .019*sin(3.14159*along)*sin(along*18.-t*3.)*(1.-.87*charge);
    float strands = Bell((d+strand)*360.)+.53*Bell((d-strand)*400.);
    col += Ice*(.15+.87*charge)*strands*(.04*charge+.67*Bell((frac(phase)-along)*13.)+.46*Bell((frac(phase-.43)-1.+along)*15.));
    col += Ice*exp(-r*17.)*Bell((r-.23*frac(phase))*185.)*.48;
    return col;
}

float StarHash(int2 q) {
    uint2 u = uint2(q+int2(1024,2048));
    uint h = u.x*1664525u+u.y*1013904223u;
    h ^= h>>16u; h *= 2246822519u; h ^= h>>13u; h *= 3266489917u; h ^= h>>16u;
    return float(h&0x00ffffffu)/16777216.;
}
float3 Star(int2 cell) {
    float m = saturate((StarHash(cell+int2(13,91))-.9958)/.0042);
    if(m<=0.) return 0.;
    float k = StarHash(cell+int2(731,199));
    return lerp(float3(1,.84,.68),float3(.83,.93,1),k)*(.2+.9*m*m);
}
float2 CatalogueGrid() { return float2(floor(WarpAspect*316.+.5),316.); }
float Squeeze() { return S(Dip-.6,Dip+.42)*(1.-S(Blue-.27,Blue+.7)); }
float2 RingScale() { return 1.-float2(.33,.68)*Squeeze(); }
float RouteAt(float t) {
    float a=max(0.,t-LaunchAt), b=max(0.,t-Cone), c=max(0.,t-Collapse);
    return a+.011*a*a+.055*b*b+.095*c*c;
}
float DistanceAt(float t) {
    float a=max(0.,t-LaunchAt), b=max(0.,t-Cone), c=max(0.,t-Collapse);
    return a+.011*a*a+(.135+.012*b)*b*b+.008*c*c*c;
}
float2 SkyLens() {
    float cone=S(Cone-3.,Collapse+2.), bend=cone*cone;
    return float2((1.-.46*bend)*(1.-.988*pow(S(Collapse,Vacuum),1.54)),2.25*bend);
}
float2 ProjectRay(float2 ray,float2 lens) {
    return ray*(lens.x*rsqrt(1.+lens.y*dot(ray,ray)));
}
float3 StarColour(float u) {
    float3 c=lerp(float3(1.,.56,.32),float3(1.,.82,.63),smoothstep(0.,.17,u));
    c=lerp(c,float3(1.,.98,.95),smoothstep(.17,.48,u));
    c=lerp(c,float3(.79,.88,1.),smoothstep(.48,.84,u));
    return lerp(c,float3(.56,.71,1.),smoothstep(.84,1.,u));
}
float CargoRandom(inout uint seed);
struct LightPoint {
    float4 pos : SV_Position;
    float3 tint : COLOR;
    nointerpolation float3 sprite : TEXCOORD0;
};
LightPoint CatalogueVs(uint vertex : SV_VertexID, uint layer : SV_InstanceID) {
    LightPoint o=(LightPoint)0;
    o.pos=float4(3,3,0,1);
    float2 grid=CatalogueGrid();
    uint w=2*uint(grid.x), id=vertex/6u;
    int2 cell=int2(id%w,id/w)-int2(grid);
    float3 light=Star(int2(floor(DestinationStar*grid))+cell);
    if(light.r<=0. || all(cell==0)) return o;
    uint state=uint(cell.x+2048)+8192u*uint(cell.y+2048)+layer*6700417u;
    float u=CargoRandom(state), z, visibility, referenceD2;
    float2 xy;
    float cone=S(Cone-3.,Collapse+2.);
    if(layer==0u) {
        float depth=230.+520.*u;
        float2 direction=float2(cell)/316.;
        xy=direction*depth;
        referenceD2=depth*depth+dot(xy,xy);
        z=depth-DistanceAt(WarpTime);
        float angle=length(direction)/min(1.,WarpAspect);
        visibility=.71*(1.-smoothstep(0.,.32,cone)*smoothstep(.33,1.,angle));
    } else {
        uint band=(layer-1u)%3u;
        float spread=band==0u?7.2:band==1u?3.1:1.1;
        float angle=6.2831853*CargoRandom(state);
        xy=spread*sqrt(-2.*log(max(.00001,CargoRandom(state))))*float2(cos(angle),sin(angle));
        float farPlane=8.+3.*spread;
        z=(u+(layer>3u?1.:0.))*(RouteAt(Vacuum)+farPlane)-DistanceAt(WarpTime);
        referenceD2=.11*farPlane*farPlane;
        visibility=1.-smoothstep(.46*farPlane,farPlane,z);
    }
    if(z<=.04 || visibility<=0.) return o;
    float3 colour=StarColour(CargoRandom(state));
    float rank=CargoRandom(state);
    float luminosity=max(light.r,max(light.g,light.b))*referenceD2*(layer==0u?1.:.48+1.1*rank*rank+4.*pow(rank,16.));
    float flux=luminosity/(dot(xy,xy)+z*z);
    float2 lens=SkyLens(), ray=(xy/z)*RingScale();
    float diameter=lens.x/(1.+lens.y*dot(ray,ray));
    float arms=smoothstep(.38,1.65,flux)*smoothstep(.25,1.,diameter);
    float twinkle=.95+.05*sin(WarpTime*(1.1+2.*u)+54.*u);
    o.tint=lerp(colour,sqrt(float3(.35,.75,1.38)),cone*.94)*sqrt(flux/(1.+flux*.82))*twinkle*visibility*diameter*diameter;
    float2 centre=FilmGrid*(.5+ProjectRay(ray,lens)/float2(WarpAspect,-1.));
    o.sprite=float3(centre,arms);
    const float2 corners[6]={float2(-1,-1),float2(1,-1),float2(-1,1),float2(-1,1),float2(1,-1),float2(1,1)};
    float2 pixel=centre+corners[vertex%6u]*(arms>0.?2.:1.);
    o.pos=float4((pixel/FilmGrid*2.-1.)*float2(1,-1),0,1);
    return o;
}
float4 StarlightPs(LightPoint i) : SV_Target {
    if(i.sprite.z<0.) return float4(i.tint,1.);
    float2 d=abs(i.pos.xy-i.sprite.xy), weight=1.-smoothstep(.14,.96,d);
    float arms=dot(weight,1.-smoothstep(.14,.96,abs(d-1.)));
    float halo=max(0.,exp(-1.15*dot(d,d))-.01);
    return float4(i.tint*(weight.x*weight.y+i.sprite.z*(.22*arms+.20*halo)),1.);
}

float CargoRandom(inout uint seed) {
    seed = seed*747796405u+2891336453u;
    uint x = ((seed>>((seed>>28u)+4u))^seed)*277803737u;
    return float((x>>22u)^x)/4294967296.;
}
float PulseClock(float seconds) {
    float n = max(0.,(seconds-CountAt)/BeatPair);
    return seconds+.092*(floor(n)+smoothstep(0.,.17,frac(n)));
}
float2 CargoBirth(float born) {
    if(EmpViewWorldSize.y<=0.) return (CargoUV-.5)*float2(WarpAspect,1)*316.;
    uint tick = uint(born*32.) & 63u;
    float4 pair = CargoOrigins[tick/2u];
    float2 origin = (tick & 1u) ? pair.zw : pair.xy;
    return (origin-EmpCamWorld)*(316./EmpViewWorldSize.y);
}
LightPoint CargoVs(uint id : SV_VertexID) {
    LightPoint o;
    o.sprite=float3(0,0,-1);
    o.pos = float4(3,3,0,1); o.tint = 0.;
    uint slot = id/5u, arm = id%5u, lane = slot%128u;
    float bank = float(slot/128u), t = WarpTime;
    uint seed = lane+2719u;
    float jitter = CargoRandom(seed);
    float delay = lane%10u<4u ? .15*jitter*jitter : lane%10u<7u ? BeatPair*.25+.14*jitter*jitter : jitter*BeatPair;
    float cycle = bank+2.*floor(((t-CargoAt-delay)/BeatPair-bank)*.5);
    if(cycle<0.) return o;
    float born = CargoAt+cycle*BeatPair+delay;
    float age = PulseClock(t)-PulseClock(born);
    if(age<0. || age>1.82) return o;
    seed = uint(cycle)*128u+lane+4517u;
    float anomaly = smoothstep(CargoAt+3.5*BeatPair,SyncAt,born);
    float sync = smoothstep(SyncAt-.45,CountAt+.3,born);
    float count = smoothstep(CountAt-1.,LaunchAt-1.35,born), last = LaunchAt-BeatPair;
    float emission = (.18+.095*anomaly+.19*sync+.27*count)*(1.-smoothstep(last+.03,last+.39,born));
    if(CargoRandom(seed)>emission) return o;
    float kind = CargoRandom(seed);
    bool captured = kind<sync*(.13+.47*count);
    bool bound = !captured && kind>1.-anomaly*(.27-.13*count);
    float lifetime = lerp(.55,1.63,CargoRandom(seed));
    if(bound || captured) lifetime = 1.14+.67*CargoRandom(seed);
    float u = age/lifetime;
    if(u>=1.) return o;

    float angle = 6.2831853*CargoRandom(seed);
    float twist = 2.*CargoRandom(seed)-1.;
    float speed = 29.+54.*CargoRandom(seed);
    float lift = 16.+24.*CargoRandom(seed);
    float phase = 6.2831853*CargoRandom(seed);
    float frequency = 3.7+5.*CargoRandom(seed);
    float closeStart = last+.21*CargoRandom(seed);
    float closeEnd = LaunchAt-.18-.26*CargoRandom(seed);
    float pull = 0.;
    if(captured) pull = smoothstep(.24+.13*CargoRandom(seed),.93,u);
    float feed = CargoRandom(seed);
    float hot = CargoRandom(seed);
    if(arm!=0u && hot<=.945) return o;

    float2 dir = float2(cos(angle),sin(angle)), normal = float2(-dir.y,dir.x);
    float flutter = sin(phase+age*frequency)-sin(phase);
    float2 p = dir*(1.2+speed*age/(1.+age*1.14));
    p += normal*(twist*age*age*9.+flutter*age*2.4);
    p.y += age*(lift+3.5*age);
    if(bound) {
        float arc = sin(3.14159265*u);
        p = dir*(1.3*(1.-u)+speed*.5*arc);
        p += normal*arc*(twist*42.*(u-.44)+flutter*1.9);
        p.y += arc*lift*.41;
    }
    if(p.y<0.) p.y = -10.*(1.-exp(.1*p.y));
    p += CargoBirth(born);

    float2 size = float2(WarpAspect,1)*316.;
    float2 chest = (CargoUV-.5)*size;
    float2 ray = WarpStar(WarpAspect,t,DestinationStar)*316.-chest;
    if(captured) {
        float2 across = float2(-ray.y,ray.x)/max(.001,length(ray));
        float along = (.19+.72*feed)*pull;
        float bend = twist*(1.-pull)*22.+1.6*sin(phase+age*11.);
        p = lerp(p,chest+ray*along+across*bend,pull);
    }
    float close = smoothstep(closeStart,closeEnd,t);
    float2 endPoint = chest;
    if(captured || feed>.66) endPoint += ray*(.32+.65*feed)*close;
    p = lerp(p,endPoint,close);

    float intensity = smoothstep(0.,.078,age)*(1.-smoothstep(captured ? .84 : bound ? .86 : .71,1.,u));
    intensity *= .48+.52*smoothstep(2.,9.,length(p-chest));
    intensity *= (1.-smoothstep(.77,1.,close))*(.85+.15*cos(phase+age*11.));
    float3 tint = lerp(float3(.055,.51,.88),float3(.21,.95,1.17),CargoRandom(seed));
    tint = lerp(tint,float3(.71,1.,1.),saturate(.61*pull+.25*close+.35*pow(hot,6.)));
    float3 light = saturate(tint*intensity*(.81+.35*hot+.29*pull+.21*count));
    o.tint = light*light*(arm==0u ? 1. : .073);
    float2 pixel = floor((.5+p/size)*FilmGrid)+.5;
    if(arm!=0u) pixel += arm<=2u ? float2(arm==1u ? -1 : 1,0) : float2(0,arm==3u ? -1 : 1);
    o.pos = float4((pixel/FilmGrid*2.-1.)*float2(1,-EmpYSign),0,1);
    return o;
}

float3 Flyby(float2 p, float at, float angle, float3 tint, float mass) {
    float k = WarpTime-at;
    if(k< -2.5 || k>.64) return 0.;
    float atDepth=.12*(1.+.022*(at-LaunchAt));
    float z=DistanceAt(at)+atDepth-DistanceAt(WarpTime);
    if(z<=0.) return 0.;
    float2 centre=WarpTurn(float2(.625,.029*sin(1.25)),angle)*atDepth;
    float2 delta=(p/RingScale()*z-centre)/(mass*pow(.625,1.52)*atDepth);
    float d=length(delta), intensity=smoothstep(-2.5,-.85,k)*smoothstep(0.,.28*atDepth,z);
    float3 core = tint*(1.04+.3*Noise(delta*9.+k*.45))+1.5*(1.-smoothstep(.8,1.03,d));
    float3 halo = tint*(.88*exp(-max(0.,d-.94)*1.84)+.22*exp(-d*.38));
    return lerp(halo,core,1.-smoothstep(.98,1.02,d))*intensity;
}
float3 FlightCloud(float2 p, float depth, float2 offset, float tilt, float2 lens) {
    if(depth<=0.) return 0.;
    float2 ray=WarpTurn(p,tilt), q=ray*depth+offset;
    float whirl=Clouds(q*float2(2.1,3.8)+9.);
    float high=Clouds(q*float2(3.1,7.3)+1.61*whirl);
    float w=q.y-.12*sin(3.7*q.x+offset.x)+.25*(whirl-.5);
    float lane=Bell(w*4.7)*(.27+.8*high)+.86*Bell((w+.12*high)*14.);
    float front=depth-.31;
    float dark=Clouds((ray*front+offset)*float2(6.3,11.2)+2.);
    float veil=smoothstep(0.,.42,front)*smoothstep(.4,.72,dark);
    float3 colour=lerp(float3(.45,.17,.64),float3(.036,.52,.86),smoothstep(.23,.68,whirl));
    colour=lerp(colour,float3(.6,.79,1.),smoothstep(.56,.85,high));
    float2 cell=floor(q*float2(2.4,5.2)*148.);
    float seed=Hash(cell);
    float twinkle=1.+.52*sin(WarpTime*(3.+4.*frac(seed*199.))+6.2831853*Hash(cell+17.));
    float diameter=lens.x/(1.+lens.y*dot(p,p));
    float sparks=lerp(.025,step(.975,seed)*twinkle,smoothstep(.12,.65,diameter));
    return (colour*pow(abs(high),1.6)*1.23+float3(.48,.6,.9)*sparks*high*.39)
        *lane*(1.-.9*veil)*smoothstep(0.,.49,depth);
}
static const float4 CloudPath[12]={
    float4(74,10.3,.21,.34),float4(91,11.6,-.23,-.88),float4(107,10,.19,-.49),
    float4(121,8.5,-.16,.67),float4(134,9.2,.25,1.16),float4(146,8.8,-.17,-.36),
    float4(157,8.1,.14,-.86),float4(167,7.5,-.23,.22),float4(176,7.2,.18,.78),
    float4(184,6.7,-.21,-.61),float4(191,6.4,.16,1.26),float4(197,6.2,-.19,-.23)
};
float3 Nebula(float2 p,float2 lens) {
    float travel=DistanceAt(WarpTime);
    float early=S(Amber-2.,Dip)*(1.-S(Dip-.1,Dip+1.4));
    float3 light=0.;
    [branch] if(early>0.) light+=.36*early*FlightCloud(p,(RouteAt(Blue+.8)-travel)/7.,float2(2.3,.17),-.39,lens);
    float rise=S(Blue-.14,Drift+2.);
    [branch] if(rise>0.) light+=rise*FlightCloud(p,(RouteAt(Cone+3.8)-travel)/21.,float2(.32,.18),-.53,lens);
    [branch] if(rise>0.) light+=rise*(.55+.4*S(Drift,Cone))*FlightCloud(p,(RouteAt(Collapse+6.)-travel)/37.,float2(4.7,-.19),-.62,lens);
    [loop] for(int i=0;i<12;i++) {
        float4 cloud=CloudPath[i];
        float depth=(cloud.x-travel)/cloud.y;
        if(depth<=0.) continue;
        if(depth>=3.7) break;
        float2 local=WarpTurn(p,cloud.w)*depth+float2(0.,cloud.z);
        float edge=length(local*float2(.61,1.));
        if(edge>1.05) continue;
        float x=7.7+i*3.83;
        float weight=(1.-smoothstep(1.25,3.7,depth))*(1.-smoothstep(.48,1.05,edge));
        light+=weight*FlightCloud(p,depth,float2(x,cloud.z+.12*sin(3.7*x+x)),cloud.w,lens);
    }
    return light;
}
float3 Trails(float2 p, float r, float burst) {
    bool singleWave=WarpTime<Collapse-2.;
    float start=WarpTime<Blue?.07:Blue-LaunchAt+.25;
    float since=WarpTime-LaunchAt-start;
    if(singleWave) {
        if(since<0. || since>2.2) return 0.;
        burst=WarpTime<Blue?1.31:.65;
    } else if(burst<.01) return 0.;
    if(r<.001) return 0.;
    float polar = atan2(p.y,p.x)/6.2831853+.5;
    float3 c = 0.;
    [unroll] for(int i=0;i<3;i++) {
        float lanes = 73.+i*48., x = polar*lanes, seed = Hash(float2(floor(x),i+71.));
        float surge = max(0.,WarpTime-Collapse);
        float rate=.37+.39*seed+.11*i;
        float phase=frac(seed*125.+(WarpTime-LaunchAt+surge*surge*.15)*rate);
        if(singleWave) {
            float delay=frac(seed*125.+start*rate)*(WarpTime<Blue?.38:.34);
            phase=(since-delay)*2.15*rate;
            if(phase<0.) continue;
        }
        float head = (exp(-3.9+4.26*phase)-r)/Px;
        float width = abs(frac(x)-.5)*6.28*r/(Px*lanes), tail = head/(1.+r*burst*(12.+seed*106.));
        if(width<.56 && tail>=0. && tail<1.) {
            float3 ice = lerp(float3(.28,.32,.79),Ice,seed);
            c += lerp(ice,1.25,step(head,1.))*ceil((1.-tail)*4.)*.25*seed*min(1.,burst*2.);
        }
    }
    return c;
}
float3 PassageLight(float2 screen,float cone,float crush,float speed) {
    float2 lens=SkyLens();
    float invSlope=lens.x*lens.x-lens.y*dot(screen,screen);
    float2 p=screen*rsqrt(max(1.e-10,invSlope));
    float t=WarpTime,age=t-LaunchAt,r=max(length(p),.0001);
    float fold = 0.;
    const float crossings[10] = {39.830727,47.467091,57.285273,63.830727,68.194364,72.558,76.921636,81.285273,84.558,86.739818};
    [unroll] for(int i=0;i<10;i++) {
        float phase = (t-crossings[i])*(.91+.41*cone);
        if(phase>=0. && phase<1.) fold += Bell((r-.02-1.55*phase*phase)*46.)*smoothstep(0.,.12,phase);
    }
    float aperture = .24+.029*sin(age*1.5)+.054*sin(age*.45);
    float2 plane=p/RingScale();
    float edge=length(plane)-aperture, shell=Bell(edge*42.);
    float deflect=fold*.11+shell*.096;
    float2 bent=p*(1.+deflect);
    float2 pixel=FilmGrid*(.5+ProjectRay(bent,lens)/float2(WarpAspect,-1.));
    float3 stars=saturate(Terrain.Load(int3(floor(pixel),0)).rgb);
    float2 sky=(DestinationStar-.5)*float2(WarpAspect,1.)+p*(1.+deflect+speed*2.)/(1.+2.83*speed*r);
    float dust=smoothstep(.36,.8,Clouds(sky*3.+float2(4.,2.)));
    float3 field=float3(.018,.026,.046)*Bell((sky.y-sky.x*.42+.08)*4.2)*dust;
    float3 col=pow(saturate(field*(2.51*field+.03)/(field*(2.43*field+.59)+.14)),1./2.2)*(1.-.64*speed);
    float arc = Clouds(p/r*3.7+r*2.8-age*.31);
    float ring = .053*shell+.26*step(abs(edge),Px*.59)+.07*step(abs(edge-.008),Px*.52);
    float wake = Bell((t-Blue-.06)*2.85)+.58*Bell((t-Amber-.09)*3.);
    col += float3(.28,.48,1.3)*ring*speed*(.2+1.1*arc)*(1.+wake)*(1.-.83*S(Blue,Drift));
    col += Ice*fold*.33*(.22+arc);
    col += Flyby(p,Amber,-2.49,Gold,.157)+Flyby(p,Blue,.51,float3(.52,.74,1.55),.345);
    col += wake*(.08+.21*shell)*lerp(Gold,Ice,S(Dip,Blue));
    float burst=1.82*S(Collapse-2.,Vacuum-1.);
    float3 streaks=Trails(p,r,burst);
    if(burst>.01) {
        float2 offset=float2(-p.y,p.x)*(.33*Px/max(Px,length(screen)));
        streaks=max(streaks,.76*max(Trails(p+offset,r,burst),Trails(p-offset,r,burst)));
    }
    col+=streaks;
    col = lerp(col,float3(.36,.78,1.32)*max(col.r,max(col.g,col.b)),cone*.86);
    float3 gas=Nebula(bent/RingScale(),lens);
    gas=lerp(gas,float3(.36,.78,1.32)*max(gas.r,max(gas.g,gas.b)),cone*.86);
    col+=gas*(1.-.54*S(Collapse,Collapse+5.));
    float r2=dot(p,p);
    return col*(1.+cone*.5+crush*1.4)/(1.+cone*r2*r2*.65)+stars;
}
float3 Passage(float2 p) {
    float age=WarpTime-LaunchAt, speed=S(LaunchAt,LaunchAt+.6);
    float cone=S(Cone-3.,Collapse+2.), crush=S(Collapse,Vacuum);
    float2 lens=SkyLens();
    float3 col=0.;
    [branch] if(lens.x*lens.x>lens.y*dot(p,p)) col=PassageLight(p,cone,crush,speed);
    float r=max(length(p),.0001), glow=cone+crush;
    if(crush>0. && r<.22) {
        float flux=0.;
        [unroll] for(int i=0;i<4;i++)
            flux+=saturate(Terrain.Load(int3(int2(FilmGrid*.5)+int2(i%2,i/2)-1,0)).b);
        glow*=lerp(1.,.94+.12*flux/(flux+1.),crush);
    }
    float arc=Clouds(p/r*3.7+r*2.8-age*.31);
    col+=Ice*glow*exp(-r*(16.+crush*19.))*(.36+arc);
    col += Glint(p,lerp(.012,.003,crush),float3(.22,.57,1.7))*(.78+.26*speed);
    return col*(1.-S(Vacuum-.18,Vacuum));
}

float2 Swirl(float2 p, float2 eye, float strength) {
    float2 v = p-eye;
    return eye+WarpTurn(v,strength*exp(-19.*dot(v,v)));
}
float Weather(float3 n) {
    float2 p = n.xy/(.68+.32*n.z);
    p += .055*float2(Clouds(p*8.),Clouds(p*9.+1.))-.027;
    p = Swirl(p,float2(-.39,.02),2.45);
    p = Swirl(p,float2(.54,-.48),-1.65);
    p = Swirl(p,float2(.14,.55),1.86);
    p.y += .055*sin(6.*p.x+4.*p.y)+.004*(WarpTime-LockAt);
    float2 uv = p*float2(4.7,9.3);
    uv += 1.3*float2(Clouds(uv+2.),Clouds(uv-5.));
    return .62*Clouds(uv*.74)+.38*Clouds(p*float2(2.4,5.6)+float2(5.2,-.015*(WarpTime-LockAt+45.)));
}
float3 Globe(float2 q, float radius, float3 sky) {
    float r = length(q), aa = Px/max(radius,Px);
    if(r>1.35+aa) return sky;
    float3 n = float3(q,sqrt(saturate(1.-r*r)));
    float light = dot(n,normalize(float3(-.82,.62,.33)));
    float lit = smoothstep(-.25,.66,light), edge = abs(r-1.);
    float3 haze = lerp(float3(.025,.18,.74),float3(.25,.72,1.3),lit);
    sky += haze*(.08+lit)*(.50*exp(-edge*74.)+.16*exp(-edge*14.));
    if(r>1.+aa) return sky;
    float day = smoothstep(-.34,.83,light), grazing = pow(saturate(1.-n.z),1.6);
    float cover = smoothstep(.27,.73,Weather(n));
    float3 sea = lerp(float3(.04,.07,.17),float3(.095,.42,.71),day);
    float3 vapor = lerp(float3(.09,.14,.29),float3(.96,1.02,1.06),day);
    float3 col = lerp(sea,vapor,.17+.79*cover);
    float3 veil = lerp(float3(.045,.11,.28),float3(.54,.84,1.04),lit);
    col = lerp(col,veil,.22+.42*grazing)+haze*lit*(.09+.44*grazing);
    col += float3(.58,.72,.86)*lit*exp(-edge*98.);
    return lerp(col,sky,smoothstep(1.-aa,1.+aa,r));
}
float3 Receive(float2 p) {
    float t = WarpTime;
    float2 v = p-float2(-.31*WarpAspect,.212)*S(SunAt+1.4,LockAt-.52);
    float d = length(v)/lerp(.13,1.,S(SunAt,LockAt+.48));
    float disc = 1.-smoothstep(.0198,.0242,d);
    float3 sun = sqrt(float3(1.,.46,.058)*(disc*2.8+exp(-34.*d)*.14)/.72)*S(SunAt,SunAt+1.36);
    float2 uv = DestinationStar+v/float2(WarpAspect,1);
    float3 sky = sun+sqrt(Star(int2(floor(uv*CatalogueGrid()))))*S(SunAt+1.15,EarthAt+.65)*(1.-smoothstep(.32,1.,sun.r));
    if(t<EarthAt) return sky;
    float lock = S(LockAt,Fall), fall = S(Fall,Flash-.04), ignition = S(Flash-.44,Flash);
    float skip = Bell((t-Capture)*16.);
    float radius = .002+(.025*S(EarthAt,EarthAt+2.2)+.215*S(EarthAt+1.2,LockAt+1.1)+.062*lock)*(1.+.09*skip)/max(.018,1.-1.04*fall);
    v = p-float2(.152*min(1.,WarpAspect),-.065)*(1.-lock);
    float r = length(v), wave = r-1.14*(1.-lock);
    float tremor = Bell(wave*25.)*S(LockAt,LockAt+.6)*(1.-fall);
    float2 q = (v*(1.+.14*tremor+.1*skip)+float2(skip*.03,0.))/radius+float2(.13,-.125);
    float3 col = Globe(q,radius,sky)+Ice*(.16*tremor+.07*skip);
    if(t>LockAt-.09) {
        float signal = Beat(t-LockAt)*S(LockAt-.09,LockAt)*(1.-S(Capture+.44,Capture+.71))+.62*lock+fall;
        col += Glint(v,.004+.003*lock,Ice)*signal;
        float ring = abs(r-.25*frac((t-LockAt)/BeatPair));
        col += Ice*exp(-ring*480.)*exp(-r*17.)*.62*(1.-fall);
    }
    if(t>Fall) {
        float2 dir = v/(r+.0001);
        float streak = pow(abs(Noise(dir*240.+t*3.)),5.)+.5*pow(abs(Noise(dir*48.-t)),4.);
        col = lerp(col,float3(.13,.48,.86)+Ice*streak*4.,fall)+Ice*(streak+.6)*fall*.68/(r+.04);
    }
    return lerp(sky,lerp(col,float3(4.,6.,7.),ignition),S(EarthAt,EarthAt+.36));
}
float3 CloseLink(float2 p) {
    float h = 1.-S(Flash+.28,Flash+.68), w = 1.-S(Flash+.66,Flash+1.14);
    float d = length(max(abs(p)-float2(.56*WarpAspect*w+.002,.61*h+.001),0.));
    float scan = Noise(floor(float2(p.y*316.,(WarpTime-Flash)*60.)));
    float3 col = float3(.84,1.08,1.18)*(1.+.17*scan)*exp(-d*280.);
    return (col+Ice*exp(-d*32.)*.45+Glint(p,.009,Ice)*(1.-h))*(1.-S(Off-.32,Off));
}
float4 WarpPs(float4 position : SV_Position, float2 uv : TEXCOORD0) : SV_Target {
    float2 p = (uv-.5)*float2(WarpAspect,EmpYSign);
    float3 c = 0.;
    if(WarpTime<LaunchAt) c = Summit(p);
    else {
        if(WarpTime<Vacuum) c = Passage(p);
        else if(WarpTime>=SunAt && WarpTime<Off) c = WarpTime<Flash ? Receive(p) : CloseLink(p);
        float3 x = c*c*.72;
        c = saturate((x*(2.51*x+.03))/(x*(2.43*x+.59)+.14));
        c = pow(floor(pow(c,1./2.2)*32.+.5)/32.,2.2);
    }
    float white = S(LaunchAt-.042,LaunchAt)*(1.-S(LaunchAt+.032,LaunchAt+.22));
    return float4(lerp(c,float3(.83,1,1),white),WarpTime<LaunchAt ? 1.-white : 0.);
}
float2 Impact(float a, float side) {
    if(a<0. || a>=1.2) return 0.;
    float shake = smoothstep(0.,.014,a)*exp(-4.4*a)*(1.-smoothstep(.50,.82,a));
    float2 fast = float2(.62*sin(155.*a)+.38*sin(242.*a+1.1),-.14*cos(185.*a+.4));
    float decay = exp(-2.15*a)*(1.-smoothstep(.82,1.2,a));
    return .038*shake*fast+.009*decay*float2(1.9*side*sin(12.4*a),-.9*sin(9.6*a));
}
struct Presentation { float4 pos : SV_Position; float2 uv : TEXCOORD0; nointerpolation float2 shift : TEXCOORD1; };
Presentation PresentVs(uint i : SV_VertexID) {
    float t = WarpTime, charge = pow(S(CountAt,LaunchAt),1.35);
    float count = (.12*S(CountAt-.14,CountAt)+.58*charge)*(1.-S(LaunchAt-.04,LaunchAt));
    float flight = S(LaunchAt+.08,LaunchAt+.48)*(1.-S(Vacuum-.25,Vacuum));
    float surge = pow(S(Collapse,Vacuum),1.32), hush = S(Dip-.4,Dip+.29)*(1.-S(Blue-.32,Blue));
    float2 offset = .0155*float2(.55*sin(78.*t)+.45*sin(123.*t+1.7),-.55*cos(71.*t+.8)-.45*sin(113.*t+2.4));
    offset *= count+flight*(.14-.115*hush+.65*surge);
    offset += .48*Impact(t-LaunchAt,1.)+.16*Impact(t-Amber,-1.)+.23*Impact(t-Blue,1.);
    offset += .15*Impact(t-Capture,-1.)+.13*Impact(t-Flash+.28,1.);
    Presentation o;
    o.uv = float2((i << 1) & 2, i & 2);
    o.pos = float4(o.uv*float2(2,-2)+float2(-1,1),0,1);
    o.shift = offset/float2(WarpAspect,EmpYSign);
    return o;
}
float4 PresentPs(Presentation i) : SV_Target {
    int2 pixel = int2(i.pos.xy / FilmZoom);
    float2 center = (pixel+.5)/FilmGrid;
    float4 film = all(i.shift==0.) ? Terrain.Load(int3(pixel,0)) : Terrain.SampleLevel(LinearClamp,center+i.shift,0);
    [branch] if(film.a>0.) {
        float3 world = all(i.shift==0.) ? Scene.Load(int3(i.pos.xy,0)).rgb : SceneAt(i.uv+i.shift);
        film.rgb += world*film.a;
    }
    return float4(film.rgb,1);
}
