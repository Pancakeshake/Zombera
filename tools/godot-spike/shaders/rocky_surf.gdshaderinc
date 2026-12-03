// Sparse 24 m contact pages carry signed metres, the outward normal and a cliff/rock flag.
uniform sampler2D rock_surf_index : filter_nearest, repeat_disable;
uniform sampler2DArray rock_surf_pages : filter_linear, repeat_disable;
uniform vec4 rock_surf_bounds = vec4(0.0);

vec4 surf_contact(vec2 p) {
    vec4 empty = vec4(6.0,0.0,0.0,0.0);
    if (rock_surf_bounds.z <= 0.0) return empty;
    vec2 uv = (p - rock_surf_bounds.xy) * rock_surf_bounds.zw;
    if (any(lessThan(uv,vec2(0.0))) || any(greaterThanEqual(uv,vec2(1.0)))) return empty;
    vec2 key = round(textureLod(rock_surf_index,uv,0.0).rg * 255.0);
    float layer = dot(key,vec2(1.0,256.0)) - 1.0;
    if (layer < 0.0) return empty;
    vec2 sub = (fract((p-rock_surf_bounds.xy)/24.0)*96.0+1.0)/98.0;
    vec4 value = textureLod(rock_surf_pages,vec3(sub,layer),0.0);
    vec2 n = value.gb * 2.0 - 1.0;
    return vec4(value.r*12.0-6.0,n/max(0.01,length(n)),value.a);
}

float surf_noise(vec2 p) {
    vec2 i = floor(p), f = fract(p);
    vec4 keys = mod(i.x+vec4(0,1,0,1),256.0)+mod(i.y+vec4(0,0,1,1),256.0)*157.0;
    vec4 h = fract(keys * 0.1031);
    h *= h + 33.33;
    h = fract(h*(h+h));
    vec2 u = f*f*(3.0-2.0*f);
    return mix(mix(h.x,h.y,u.x),mix(h.z,h.w,u.x),u.y);
}

struct SurfWave {
    float phase;
    float hit;
    float strength;
    float near_rock;
    float lee;
    vec2 sea;
    vec2 front;
};

SurfWave surf_wave(vec2 p, vec4 coast, vec4 contact, float t) {
    SurfWave w;
    vec2 sea = coast.gb*2.0-1.0;
    sea /= max(0.01,length(sea));
    float shore = coast_inland(coast);
    float d = max(contact.x,0.0);
    float near_rock = (1.0-smoothstep(2.3,5.92,d))*smoothstep(-4.0,-1.3,contact.x);
    vec2 n = contact.yz;
    float facing = clamp(dot(n,sea),-1.0,1.0);
    float lee = (1.0-smoothstep(-0.92,0.90,facing)) * (1.0-contact.w);
    vec2 hit_pos = p - n*d;
    // Evaluate arrival at the rock first. Side and lee faces lag the oncoming swell.
    w.hit = coast_phase(hit_pos,shore+d*facing,t) - lee*(0.11+0.055*lee);
    float incoming = coast_phase(p,shore,t);
    w.phase = mix(incoming,w.hit+d*0.073,near_rock*(1.0-0.24*lee));
    vec2 bend = mix(sea,n,near_rock*(0.66-0.22*lee));
    w.front = bend/max(0.22,length(bend));
    w.sea = sea;
    w.near_rock = near_rock;
    w.lee = lee;
    float set = 0.77+0.23*sin(t*0.23 + dot(p,vec2(0.014,-0.022)));
    float shoal = 1.0-smoothstep(18.0,71.0,-shore);
    w.strength = set*mix(0.43,1.0,coast.a)*max(near_rock,shoal)*(1.0-smoothstep(5.0,18.0,shore));
    return w;
}

// The steeper leading face rolls over, then sheds water from the foot of the wall.
vec2 surf_crest(float phase) {
    float s = fract(phase+0.5)-0.5;
    float a = clamp((s+0.16)/0.15,0.0,1.0), b = clamp((s-0.008)/0.29,0.0,1.0);
    float rise = a*a*(3.0-2.0*a), fall = 1.0-b*b*(3.0-2.0*b);
    float gradient = (6.0*a*(1.0-a)/0.15)*fall - rise*(6.0*b*(1.0-b)/0.29);
    return vec2(rise*fall-0.19,gradient*0.068);
}

float surf_impact(float hit) {
    float age = fract(hit+0.045);
    return smoothstep(0.0,0.13,age)*(1.0-smoothstep(0.14,0.55,age));
}

float surf_lift(SurfWave w, vec4 contact) {
    float lift = surf_crest(w.phase).x * (0.54+0.18*w.near_rock);
    float foot = exp(-0.88*max(contact.x,0.0));
    return w.strength*(lift+w.near_rock*foot*surf_impact(w.hit)*(0.48+0.38*contact.w)*(1.0-0.39*w.lee));
}

// Cellular films enclose holes, thin into filaments and disappear below a pixel at distance.
float surf_lace(vec2 p, float pixel_m) {
    float warp = surf_noise(p*0.55);
    float cells = surf_noise(p*2.25+vec2(warp*1.65,-warp));
    float line = 1.0-smoothstep(0.026,0.153,abs(cells-0.52));
    return mix(0.42,0.16+0.84*line,1.0-smoothstep(0.1,0.63,pixel_m));
}

float surf_surface_foam(vec2 p, SurfWave w, vec4 contact, float t, float pixel_m) {
    float d = max(contact.x,0.0);
    float phase = fract(w.phase+0.5)-0.5;
    float age = fract(w.hit+0.045);
    vec2 side = vec2(-w.front.y,w.front.x);
    float group = surf_noise(p*0.15+w.sea*t*0.045);
    float lobe = smoothstep(0.15,0.76,group);
    vec2 advected = p+w.front*(t*1.23)+side*(0.48*group);
    float slip = (surf_noise(advected*0.72)-0.5)*0.059;
    float lip = smoothstep(-0.094,-0.028,phase+slip)*(1.0-smoothstep(0.025,0.18,phase+slip));
    float incident = lip*(0.24+0.76*lobe)*(0.27+0.73*surf_lace(advected,pixel_m));
    float hit = surf_impact(w.hit);
    float boil = exp(-d*0.83)*hit*(0.70+0.30*group);
    // A finite return front leaves the contact after impact and moves out at about 1.3 m/s.
    // Its inner edge clears as it recedes, leaving open water before the next crest.
    float reach = (age-0.22)*(8.9 + 2.3*group);
    float delta = d-reach;
    float back = smoothstep(0.22,0.38,age)*(1.0-smoothstep(0.76,0.98,age))
        *smoothstep(-2.8,-0.62,delta)*(1.0-smoothstep(0.13,1.12,delta));
    vec2 drain = contact.yz + w.sea*0.74;
    drain /= max(0.22,length(drain));
    vec2 out_uv = p-drain*max(reach,0.0)*0.91+side*(group-0.5)*0.64;
    float threads = surf_lace(out_uv,pixel_m);
    float broken = smoothstep(0.21,0.68,surf_noise(out_uv*0.46+7.2));
    float backwash = back*(0.24+0.76*broken)*(0.22+0.78*threads);
    float contact_foam = boil*(0.36+0.64*threads)*(1.0-0.42*w.lee) + backwash*0.87;
    float local = 1.0-smoothstep(4.1,5.94,d);
    return clamp(w.strength*(incident*(0.49+0.38*w.near_rock)+local*contact_foam),0.0,0.94);
}

// Return the aerated runup and the later wet rock film for the same incident wave as the water.
vec2 surf_face(vec3 world, vec3 normal, vec4 coast, float t, float pixel_m) {
    if (world.y < -0.20 || world.y > 2.65 || pixel_m > 1.0 || coast_inland(coast) > 12.0) return vec2(0.0);
    vec2 contact_xz = world.xz + normal.xz*(max(0.0,world.y)*normal.y/max(0.22,dot(normal.xz,normal.xz)));
    vec4 contact = surf_contact(contact_xz);
    if (abs(contact.x) > 2.8) return vec2(0.0);
    SurfWave w = surf_wave(contact_xz,coast,contact,t);
    float age = fract(w.hit+0.045);
    float fingers = surf_noise(world.xz*0.84+vec2(world.y*0.34,-world.y*0.21));
    float drive = w.strength*(1.0-0.50*w.lee)*mix(0.68,1.0,1.0-max(normal.y,0.0));
    float peak = (0.82 + contact.w*0.86 + 0.62*fingers)*drive;
    float top = -0.07 + peak*surf_impact(w.hit);
    float edge = world.y-top;
    float sheet = smoothstep(0.01,0.09,age)*(1.0-smoothstep(0.39,0.61,age))
        *(1.0-smoothstep(-0.09,0.15,edge));
    float rim = exp(-5.7*abs(edge));
    vec2 face_uv = vec2(dot(world.xz,vec2(0.77,0.48)),dot(world.xz,vec2(-0.31,0.66)));
    float bubbles = surf_lace(face_uv+vec2(world.y*0.2,world.y*1.5-top*1.25+fingers*0.4),pixel_m);
    float wet = (1.0-smoothstep(peak-0.20,peak+0.18,world.y))*(1.0-smoothstep(0.40,0.98,age));
    float proximity = (1.0-smoothstep(1.25,2.8,abs(contact.x)))*(1.0-smoothstep(0.28,1.0,pixel_m));
    return vec2(sheet*(0.18+0.82*bubbles)*(0.42+0.58*rim),wet)*proximity;
}
