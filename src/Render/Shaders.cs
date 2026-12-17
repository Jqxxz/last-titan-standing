namespace LastTitan;

/// <summary>GLSL sources. The world shader is instanced; each instance packs colour, material type,
/// emission and an extra parameter into the bottom row of its transform matrix. Vertex colours tint sculpted models.</summary>
public static class Shaders
{
    // Material types
    public const int Plain = 0, Building = 1, Emissive = 2, Skin = 3, Metal = 4, Water = 5, Ground = 6, Sky = 7, Rubble = 8, Foliage = 9, Glass = 10, Concrete = 11;

    public const string WorldVS = @"#version 330
in vec3 vertexPosition;
in vec3 vertexNormal;
in vec4 vertexColor;
in mat4 instanceTransform;
uniform mat4 mvp;
uniform float time;
out vec3 fragPos;
out vec3 fragNormal;
out vec3 vOrigin;
out vec3 vScale;
out vec4 vColor;
flat out vec4 vData;
void main(){
    mat4 M = instanceTransform;
    vData = vec4(M[0][3], M[1][3], M[2][3], M[3][3]);
    M[0][3] = 0.0; M[1][3] = 0.0; M[2][3] = 0.0; M[3][3] = 1.0;
    vec4 wp = M * vec4(vertexPosition, 1.0);
    int type = int(vData.y + 0.5);
    mat3 m3 = mat3(M);
    vec3 n = normalize(mat3(cross(m3[1], m3[2]), cross(m3[2], m3[0]), cross(m3[0], m3[1])) * vertexNormal);
    if (type == 5) {
        float t = time; vec2 p = wp.xz;
        float a1 = p.x*0.021 + t*0.9, a2 = p.y*0.017 - t*0.7, a3 = (p.x+p.y)*0.045 + t*1.7, a4 = (p.x-p.y*0.6)*0.08 + t*2.3;
        wp.y += sin(a1)*1.1 + sin(a2)*0.9 + sin(a3)*0.35 + sin(a4)*0.15;
        float dx = cos(a1)*1.1*0.021 + cos(a3)*0.35*0.045 + cos(a4)*0.15*0.08;
        float dz = cos(a2)*0.9*0.017 + cos(a3)*0.35*0.045 - cos(a4)*0.15*0.048;
        n = normalize(vec3(-dx, 1.0, -dz));
    }
    fragPos = wp.xyz; fragNormal = n; vOrigin = M[3].xyz;
    vScale = vec3(length(M[0].xyz), length(M[1].xyz), length(M[2].xyz));
    vColor = vertexColor;
    gl_Position = mvp * wp;
}";

    public const string ShadowVS = @"#version 330
in vec3 vertexPosition;
in mat4 instanceTransform;
uniform mat4 mvp;
void main(){
    mat4 M = instanceTransform;
    M[0][3] = 0.0; M[1][3] = 0.0; M[2][3] = 0.0; M[3][3] = 1.0;
    gl_Position = mvp * (M * vec4(vertexPosition, 1.0));
}";

    public const string ShadowFS = @"#version 330
out vec4 finalColor;
void main(){ finalColor = vec4(1.0); }";

    public const string WorldFS = @"#version 330
in vec3 fragPos;
in vec3 fragNormal;
in vec3 vOrigin;
in vec3 vScale;
in vec4 vColor;
flat in vec4 vData;
out vec4 finalColor;
uniform vec3 viewPos;
uniform vec3 sunDir;
uniform vec3 sunCol;
uniform vec3 skyAmb;
uniform vec3 groundAmb;
uniform vec3 fogCol;
uniform float fogDen;
uniform float time;
uniform vec3 veinCol;
uniform float flash;
uniform vec4 lPos[24];
uniform vec4 lCol[24];
uniform int lCount;
uniform sampler2D shadowMap;
uniform mat4 lightVP;
uniform float shadowOn;
uniform float shadowTexel;
uniform int shadowTaps;
uniform float lowQ;
const float PI = 3.14159265;

float hash(vec2 p){ vec3 p3 = fract(vec3(p.xyx) * 0.1031); p3 += dot(p3, p3.yzx + 33.33); return fract((p3.x + p3.y) * p3.z); }
float hash3(vec3 p){ p = fract(p * 0.1031); p += dot(p, p.zyx + 31.32); return fract((p.x + p.y) * p.z); }
float noise(vec3 p){
    if (lowQ > 0.5) return 0.5;
    vec3 i = floor(p); vec3 f = fract(p); f = f*f*(3.0-2.0*f);
    float a = mix(mix(hash3(i), hash3(i+vec3(1,0,0)), f.x), mix(hash3(i+vec3(0,1,0)), hash3(i+vec3(1,1,0)), f.x), f.y);
    float b = mix(mix(hash3(i+vec3(0,0,1)), hash3(i+vec3(1,0,1)), f.x), mix(hash3(i+vec3(0,1,1)), hash3(i+vec3(1,1,1)), f.x), f.y);
    return mix(a, b, f.z);
}
float fbm(vec3 p){ float v=0.0, a=0.5; for(int i=0;i<4;i++){ v+=a*noise(p); p*=2.03; a*=0.5; } return v; }

// ---- atmosphere ----
vec3 hazeColor(vec3 d){
    float s = max(dot(normalize(vec3(d.x, 0.0, d.z) + vec3(0.0001)), normalize(vec3(sunDir.x, 0.0, sunDir.z))), 0.0);
    return mix(fogCol, vec3(0.98, 0.56, 0.36), pow(s, 3.0) * 0.75);
}
// cheap sky for reflections and ambient
vec3 skyLite(vec3 d){
    vec3 hz = hazeColor(d);
    vec3 c = mix(hz, vec3(0.17, 0.27, 0.52), smoothstep(0.0, 0.22, d.y));
    c = mix(c, vec3(0.035, 0.07, 0.19), smoothstep(0.2, 0.75, d.y));
    float s = max(dot(d, sunDir), 0.0);
    c += sunCol * (pow(s, 40.0) * 0.5 + pow(s, 5.0) * 0.16);
    if (d.y < 0.0) c = mix(hz, hz * 0.4, smoothstep(0.0, -0.3, d.y));
    return c;
}
vec3 skyColor(vec3 d){
    float h = d.y;
    vec3 hz = hazeColor(d);
    vec3 c = skyLite(d);
    float s = max(dot(d, sunDir), 0.0);
    c += sunCol * pow(s, 900.0) * 9.0;
    if (lowQ > 0.5) return c;
    float az = atan(d.z, d.x) - 0.33;
    float w = 0.42;
    float prof = max(0.0, 1.0 - abs(az) / w);
    float mh = 0.088 * pow(prof, 1.25);
    mh = min(mh, 0.081 + 0.004 * sin(az * 60.0));
    mh += (noise(vec3(az * 30.0, 0.0, 1.0)) - 0.5) * 0.004 * prof;
    if (h < mh && h > -0.03 && prof > 0.0) {
        float k = h / max(mh, 0.0001);
        float streak = noise(vec3(az * 55.0, h * 120.0, 3.0));
        float snow = smoothstep(0.55, 0.62, k + (streak - 0.5) * 0.25);
        float lit = 0.55 + 0.45 * smoothstep(0.15, -0.25, az);
        vec3 rock = mix(vec3(0.13, 0.16, 0.27), vec3(0.2, 0.22, 0.34), lit);
        vec3 snowCol = mix(vec3(0.55, 0.58, 0.75), vec3(1.0, 0.7, 0.68), lit);
        c = mix(mix(rock, snowCol, snow), hz, 0.42 * (1.0 - k * 0.6));
    } else if (h > 0.0) {
        vec2 uv = d.xz / (h + 0.12);
        float cl = fbm(vec3(uv * 1.3 + vec2(time * 0.008, 0.0), 0.0));
        float cm = smoothstep(0.52, 0.8, cl) * smoothstep(0.02, 0.25, h);
        vec3 cloudCol = mix(vec3(0.16, 0.18, 0.3), vec3(1.0, 0.62, 0.48), pow(s, 2.0) * 0.8 + 0.15 * (1.0 - h));
        c = mix(c, cloudCol, cm * 0.65);
        float st = step(0.9982, hash(floor(d.xz / (h + 0.05) * 300.0)));
        c += vec3(st) * smoothstep(0.35, 0.9, h) * (1.0 - cm) * 0.8;
    }
    return c;
}

const vec2 poisson[16] = vec2[](vec2(-0.94, -0.40), vec2(0.95, -0.77), vec2(-0.09, -0.93), vec2(0.34, 0.29),
    vec2(-0.92, 0.46), vec2(-0.82, -0.88), vec2(-0.38, 0.28), vec2(0.97, 0.24), vec2(0.44, -0.86), vec2(0.30, 0.86),
    vec2(-0.25, -0.31), vec2(-0.48, 0.79), vec2(0.66, -0.29), vec2(0.06, 0.53), vec2(0.82, 0.62), vec2(-0.71, -0.05));

float shadowAt(vec3 p, vec3 N){
    if (shadowOn < 0.5) return 1.0;
    float ndl = max(dot(N, sunDir), 0.0);
    vec4 lp = lightVP * vec4(p + N * (0.35 + 0.9 * (1.0 - ndl)), 1.0);
    vec3 c = lp.xyz / lp.w * 0.5 + 0.5;
    if (c.x < 0.0 || c.x > 1.0 || c.y < 0.0 || c.y > 1.0 || c.z > 1.0) return 1.0;
    float bias = 0.0004 + 0.0008 * (1.0 - ndl);
    float a = hash(p.xz * 3.1 + p.y) * 6.2831;
    mat2 rot = mat2(cos(a), -sin(a), sin(a), cos(a));
    float s = 0.0;
    int n = clamp(shadowTaps, 1, 16);
    for (int i = 0; i < 16; i++) {
        if (i >= n) break;
        float d = texture(shadowMap, c.xy + rot * poisson[i] * shadowTexel * 1.9).r;
        s += (c.z - bias > d) ? 0.0 : 1.0;
    }
    s /= float(n);
    vec2 e = min(c.xy, 1.0 - c.xy);
    return mix(1.0, s, smoothstep(0.0, 0.06, min(e.x, e.y)));
}

// GGX specular BRDF (returns specular * PI so lights keep their old brightness scale)
vec3 brdfSpec(vec3 N, vec3 V, vec3 L, vec3 F0, float rough, out vec3 F){
    vec3 H = normalize(L + V);
    float NdH = max(dot(N, H), 0.0), NdV = max(dot(N, V), 1e-3), NdL = max(dot(N, L), 1e-3), VdH = max(dot(V, H), 0.0);
    float a = max(rough * rough, 0.002), a2 = a * a;
    float dn = NdH * NdH * (a2 - 1.0) + 1.0;
    float D = a2 / (PI * dn * dn);
    float k = (rough + 1.0) * (rough + 1.0) / 8.0;
    float G = (NdV / (NdV * (1.0 - k) + k)) * (NdL / (NdL * (1.0 - k) + k));
    F = F0 + (1.0 - F0) * pow(1.0 - VdH, 5.0);
    return D * G * F / (4.0 * NdV * NdL) * PI;
}

void main(){
    int pc = int(vData.x + 0.5);
    vec3 base = vec3(float((pc >> 16) & 255), float((pc >> 8) & 255), float(pc & 255)) / 255.0;
    base *= vColor.rgb;
    int type = int(vData.y + 0.5);
    float emi = vData.z;
    float extra = vData.w;
    vec3 N = normalize(fragNormal);
    vec3 toView = viewPos - fragPos;
    float dist = length(toView);
    vec3 V = toView / max(dist, 0.001);
    vec3 fogC = hazeColor(-V);

    if (type == 7) { finalColor = vec4(skyColor(normalize(fragPos - viewPos)) + flash * 0.25, 1.0); return; }
    if (type == 2) {
        vec3 c = base * emi * 1.6;
        float fo = 1.0 - exp(-pow(dist * fogDen * 0.6, 1.3));
        if (extra > 0.5) c *= 1.0 - fo * 0.85;
        else c = mix(c, fogC, fo * 0.7);
        finalColor = vec4(c, 1.0);
        return;
    }

    vec3 albedo = base;
    vec3 emissive = vec3(0.0);
    float rough = 0.7, metal = 0.0, rimK = 0.0, sss = 0.0, glassK = 0.0;

    if (type == 1) {
        float seed = extra;
        int style = int(floor(fract(seed * 7.13) * 5.0));
        if (abs(N.y) > 0.5) {
            albedo = albedo * 0.5 * (0.75 + 0.4 * noise(fragPos * 0.5));
            if (N.y < 0.0) albedo *= 0.35;
            rough = 0.9;
        } else {
            float face = abs(N.x) > 0.5 ? (N.x > 0.0 ? 1.0 : 2.0) : (N.z > 0.0 ? 3.0 : 4.0);
            float u = abs(N.x) > 0.5 ? fragPos.z : fragPos.x;
            float v = fragPos.y;
            vec2 cs = style == 1 ? vec2(1.9, 3.9) : (style == 2 ? vec2(4.4, 3.9) : (style == 4 ? vec2(9.0, 3.9) : vec2(3.0, 3.9)));
            vec2 cell = floor(vec2(u, v) / cs);
            vec2 f = fract(vec2(u, v) / cs);
            float m;
            if (style == 1) m = step(0.05, f.x) * step(0.12, f.y) * step(f.y, 0.97);
            else if (style == 2) m = step(0.3, f.x) * step(f.x, 0.7) * step(0.35, f.y) * step(f.y, 0.82);
            else if (style == 3) m = step(0.16, f.x) * step(f.x, 0.58) * step(0.08, f.y);
            else if (style == 4) m = step(0.3, f.y) * step(f.y, 0.86);
            else m = step(0.16, f.x) * step(f.x, 0.84) * step(0.22, f.y) * step(f.y, 0.86);
            float aa = smoothstep(0.25, 0.9, max(fwidth(u / cs.x), fwidth(v / cs.y)) * 2.5);
            vec2 zone = vec2(floor(cell.x / 4.0), cell.y);
            float zoneLit = hash(zone + vec2(floor(seed * 911.0), face * 57.0));
            float lit = step(0.5 + 0.15 * fract(seed * 3.7), zoneLit) * step(0.12, hash(cell + vec2(face * 13.0, floor(seed * 97.0))));
            vec3 interior = mix(vec3(1.0, 0.78, 0.48), vec3(0.78, 0.88, 1.0), step(0.6, hash(zone * 1.7 + seed)));
            interior *= 0.75 + 0.5 * hash(cell * 3.1);
            // fake interior depth: darker toward the window frame
            interior *= 0.65 + 0.35 * smoothstep(0.0, 0.25, min(min(f.x, 1.0 - f.x), min(f.y, 1.0 - f.y)) * 2.0);
            vec3 glassTint = mix(vec3(0.04, 0.06, 0.09), mix(vec3(0.07, 0.12, 0.14), vec3(0.11, 0.09, 0.06), step(0.5, fract(seed * 13.0))), 0.6);
            float mm = mix(m, 0.5, aa);
            vec3 winLight = interior * mix(lit, 0.32, aa);
            if (v < 6.0) { mm = step(0.08, f.x) * step(f.y, 0.85); winLight = vec3(1.0, 0.8, 0.5) * 0.9 * step(0.35, hash(cell + 7.0)); }
            albedo = mix(albedo * (0.82 + 0.18 * noise(fragPos * 0.25)), glassTint, mm);
            emissive += winLight * mm * 2.0;
            float slab = smoothstep(0.03, 0.0, f.y) + smoothstep(0.97, 1.0, f.y);
            albedo *= 1.0 - 0.25 * slab * (1.0 - aa);
            vec3 lp = fragPos - vOrigin;
            float edge = abs(N.x) > 0.5 ? abs(lp.z) - vScale.z * 0.5 : abs(lp.x) - vScale.x * 0.5;
            albedo *= 1.0 - 0.3 * smoothstep(-1.2, 0.0, edge);
            rough = mix(0.85, 0.06, mm);
            glassK = mm * (style == 1 ? 1.0 : 0.7);
        }
    } else if (type == 3) {
        float n1 = noise(fragPos * 1.6);
        float n2 = noise(fragPos * 3.4 + 7.0);
        float big = noise(fragPos * 0.25);
        float scales = n1 * 0.6 + n2 * 0.4;
        albedo *= 0.86 + 0.18 * scales + 0.14 * (big - 0.5);
        // weathered hide: dark crack network between armour plates, warm/cool mottling, pale worn ridges
        float crack = abs(noise(fragPos * 0.55) - 0.5);
        albedo *= mix(0.45, 1.0, smoothstep(0.0, 0.07, crack));
        albedo *= mix(vec3(1.12, 0.98, 0.86), vec3(0.88, 0.98, 1.08), noise(fragPos * 0.09 + 3.0));
        albedo = mix(albedo, albedo * 1.5 + 0.03, smoothstep(0.62, 0.85, n2) * 0.35);
        N = normalize(N + (vec3(noise(fragPos*3.2), noise(fragPos*3.2+11.0), noise(fragPos*3.2+23.0)) - 0.5) * 0.12);
        float vein = 1.0 - smoothstep(0.0, 0.05, abs(noise(fragPos * 0.17) - 0.5));
        float vein2 = 1.0 - smoothstep(0.0, 0.035, abs(noise(fragPos * 0.4 + 9.0) - 0.5));
        emissive += veinCol * (vein + vein2 * 0.5) * extra * (0.8 + 0.2 * sin(time * 3.0 + fragPos.y * 0.2)) * 1.6;
        // wet, scaly hide: rough scales with a glossy film in the crevices
        rough = mix(0.38, 0.62, scales);
        rimK = 0.55; sss = 1.0;
    } else if (type == 4) {
        float camo = noise(fragPos * 0.35);
        albedo *= 0.75 + 0.4 * camo;
        rough = 0.38; metal = 0.25;
    } else if (type == 10) {
        albedo *= 0.25; rough = 0.04; glassK = 1.0;
    } else if (type == 5) {
        vec3 nn = normalize(N + vec3(noise(fragPos*0.12 + time*0.3) - 0.5, 0.0, noise(fragPos*0.12 - time*0.25 + 5.0) - 0.5) * 0.35);
        vec3 R = reflect(-V, nn);
        float fres = 0.02 + 0.98 * pow(1.0 - max(dot(nn, V), 0.0), 5.0);
        vec3 deep = vec3(0.01, 0.04, 0.07);
        vec3 refl = skyColor(normalize(vec3(R.x, abs(R.y), R.z)));
        vec3 c = mix(deep + skyAmb * 0.05, refl, fres * 0.92);
        c += sunCol * pow(max(dot(R, sunDir), 0.0), 400.0) * 6.0 * shadowAt(fragPos, vec3(0,1,0));
        for (int i = 0; i < lCount; i++) {
            vec3 L = lPos[i].xyz - fragPos; float d = length(L);
            float att = pow(clamp(1.0 - d / (lPos[i].w * 1.6), 0.0, 1.0), 2.0);
            c += lCol[i].rgb * att * (0.25 + pow(max(dot(R, L / d), 0.0), 40.0) * 2.5);
        }
        float fo = 1.0 - exp(-pow(dist * fogDen, 1.25));
        finalColor = vec4(mix(c, fogC, fo), 1.0);
        return;
    } else if (type == 6) {
        vec3 p = fragPos;
        float slope = 1.0 - N.y;
        vec3 grass = mix(vec3(0.13, 0.17, 0.08), vec3(0.2, 0.2, 0.11), noise(p * 0.02));
        vec3 rock = vec3(0.27, 0.25, 0.24) * (0.7 + 0.5 * noise(p * 0.08));
        vec3 sand = vec3(0.5, 0.44, 0.33) * (0.85 + 0.2 * noise(p * 0.1));
        vec3 c = mix(grass, rock, smoothstep(0.25, 0.55, slope));
        c = mix(sand, c, smoothstep(-6.0, 3.0, p.y + (p.x < -1500.0 ? 0.0 : 8.0)));
        rough = 0.9;
        if (abs(p.x) < 1512.0 && abs(p.z) < 1512.0 && p.y < -0.6 && p.y > -16.0) { c = vec3(0.32, 0.31, 0.3) * (0.8 + 0.3 * noise(p * 0.3)); }
        if (abs(p.x) < 1512.0 && abs(p.z) < 1512.0 && abs(p.y) < 0.6) {
            vec2 l = mod(p.xz + 1500.0, 120.0);
            vec2 dl = min(l, 120.0 - l);
            vec2 ia = floor((p.xz + 1500.0 + 60.0) / 120.0);
            vec2 halfW = vec2(mod(ia.x, 3.0) < 0.5 ? 15.0 : 10.0, mod(ia.y, 3.0) < 0.5 ? 15.0 : 10.0);
            float roadX = step(dl.x, halfW.x), roadZ = step(dl.y, halfW.y);
            float road = max(roadX, roadZ);
            float side = max(step(dl.x, halfW.x + 4.0), step(dl.y, halfW.y + 4.0)) - road;
            vec3 asphalt = vec3(0.06, 0.06, 0.065) * (0.8 + 0.4 * noise(p * 0.5));
            vec3 walk = vec3(0.3, 0.29, 0.28) * (0.85 + 0.2 * noise(p));
            vec3 plaza = vec3(0.19, 0.18, 0.17) * (0.8 + 0.3 * noise(p * 0.2));
            c = mix(plaza, walk, side);
            c = mix(c, asphalt, road);
            float inter = roadX * roadZ;
            float lineX = roadX * (1.0 - roadZ) * (step(dl.x, 0.3) * step(0.5, fract(p.z / 12.0)) + step(abs(dl.x - halfW.x * 0.5), 0.15));
            float lineZ = roadZ * (1.0 - roadX) * (step(dl.y, 0.3) * step(0.5, fract(p.x / 12.0)) + step(abs(dl.y - halfW.y * 0.5), 0.15));
            float zebra = inter * step(0.5, fract((p.x + p.z) / 1.6)) * (step(halfW.x - 4.0, dl.x) + step(halfW.y - 4.0, dl.y)) * 0.5;
            float paint = clamp(lineX + lineZ + zebra, 0.0, 1.0);
            c = mix(c, vec3(0.75, 0.72, 0.62), paint);
            emissive += vec3(0.9, 0.7, 0.4) * paint * 0.06;
            // slightly damp asphalt: glossier, reflects lights and sky
            rough = mix(0.85, 0.3 + 0.25 * noise(p * 0.15), road);
        }
        albedo = c * base;
    } else if (type == 8) {
        albedo *= 0.5 + 0.6 * noise(fragPos * 0.6);
        rough = 0.95;
    } else if (type == 9) {
        albedo *= 0.6 + 0.65 * noise(fragPos * 0.9);
        rough = 0.85; sss = 0.5;
    } else if (type == 11) {
        albedo *= 0.75 + 0.35 * noise(fragPos * 0.4);
        rough = 0.92;
    } else {
        rough = 0.5;
    }

    float ao = (type == 6 || type == 3) ? 1.0 : mix(0.5, 1.0, smoothstep(0.0, 16.0, fragPos.y));
    if (lowQ > 0.5) {
        // lightweight lighting for weak GPUs and software rendering
        float ndl0 = max(dot(N, sunDir), 0.0);
        vec3 hh = normalize(sunDir + V);
        vec3 c0 = albedo * (sunCol * ndl0 + mix(groundAmb, skyAmb, N.y * 0.5 + 0.5) * 1.4 * ao);
        c0 += sunCol * pow(max(dot(N, hh), 0.0), mix(16.0, 90.0, 1.0 - rough)) * (1.0 - rough) * 0.6 * ndl0;
        c0 += glassK * mix(fogC, skyAmb * 2.0, 0.5) * 0.35;
        for (int i = 0; i < lCount; i++) {
            vec3 L = lPos[i].xyz - fragPos; float d = length(L);
            float att = pow(clamp(1.0 - d / lPos[i].w, 0.0, 1.0), 2.0);
            c0 += albedo * lCol[i].rgb * att;
        }
        c0 += emissive + base * emi + rimK * pow(1.0 - max(dot(N, V), 0.0), 3.0) * skyAmb;
        float fo0 = 1.0 - exp(-pow(dist * fogDen, 1.2));
        finalColor = vec4(mix(c0, fogC, clamp(fo0, 0.0, 1.0)), 1.0);
        return;
    }
    vec3 F0 = mix(vec3(0.04), albedo, metal);
    float NdV = max(dot(N, V), 1e-3);

    // sun: GGX specular + diffuse (wrapped and tinted for skin)
    float sh = shadowAt(fragPos, N);
    float ndlRaw = dot(N, sunDir);
    float ndl = max(ndlRaw, 0.0);
    vec3 F;
    vec3 spec = brdfSpec(N, V, sunDir, F0, rough, F);
    vec3 kd = (1.0 - F) * (1.0 - metal);
    vec3 col = (kd * albedo + spec) * sunCol * ndl * sh;
    if (sss > 0.0) {
        float wrap = max((ndlRaw + 0.4) / 1.4, 0.0);
        col += albedo * sunCol * max(wrap - ndl, 0.0) * vec3(1.0, 0.45, 0.3) * 0.55 * sss * mix(0.4, 1.0, sh);
    }

    // ambient: sky irradiance from the hemisphere, specular from the sky in the reflection direction
    vec3 irr = mix(groundAmb, skyAmb, N.y * 0.5 + 0.5) + skyLite(N) * 0.18;
    vec3 Fe = F0 + (max(vec3(1.0 - rough), F0) - F0) * pow(1.0 - NdV, 5.0);
    vec3 R = reflect(-V, N);
    vec3 env = (glassK > 0.0 ? skyColor(normalize(vec3(R.x, max(R.y, -0.1), R.z))) : skyLite(normalize(vec3(R.x, max(R.y, -0.2), R.z))));
    float specOcc = mix(0.35, 1.0, sh) * ao;
    col += (1.0 - Fe) * (1.0 - metal) * albedo * irr * ao;
    col += env * Fe * specOcc * mix(1.0 - rough, 1.0, glassK) * (glassK > 0.0 ? 1.0 : 0.8);

    for (int i = 0; i < lCount; i++) {
        vec3 L = lPos[i].xyz - fragPos; float d = length(L);
        float att = pow(clamp(1.0 - d / lPos[i].w, 0.0, 1.0), 2.0);
        if (att <= 0.0) continue;
        L /= d;
        float nl = max(dot(N, L), 0.0) * 0.85 + 0.15;
        vec3 Fl;
        vec3 sl = brdfSpec(N, V, L, F0, max(rough, 0.15), Fl);
        col += (albedo * (1.0 - metal) + sl * max(dot(N, L), 0.0)) * lCol[i].rgb * nl * att;
    }
    float rim = pow(1.0 - NdV, 3.0);
    col += rim * rimK * (sunCol * 0.35 * sh + skyAmb * 0.8);
    col += emissive + base * emi;
    col += albedo * flash * 0.6;
    float fo = 1.0 - exp(-pow(dist * fogDen, 1.2));
    float hf = exp(-max(fragPos.y, 0.0) * 0.0018);
    col = mix(col, fogC, clamp(fo * mix(0.7, 1.0, hf), 0.0, 1.0));
    finalColor = vec4(col, 1.0);
}";

    public const string PostVS = @"#version 330
in vec3 vertexPosition;
in vec2 vertexTexCoord;
in vec4 vertexColor;
uniform mat4 mvp;
out vec2 fragTexCoord;
out vec4 fragColor;
void main(){ fragTexCoord = vertexTexCoord; fragColor = vertexColor; gl_Position = mvp * vec4(vertexPosition, 1.0); }";

    public const string BrightFS = @"#version 330
in vec2 fragTexCoord;
uniform sampler2D texture0;
uniform float threshold;
out vec4 finalColor;
void main(){
    vec3 c = texture(texture0, fragTexCoord).rgb;
    float l = max(c.r, max(c.g, c.b));
    float knee = threshold * 0.5;
    float soft = clamp(l - threshold + knee, 0.0, 2.0 * knee);
    soft = soft * soft / (4.0 * knee + 1e-4);
    float k = max(soft, l - threshold) / max(l, 1e-4);
    finalColor = vec4(min(c * k, vec3(24.0)), 1.0);
}";

    public const string BlurFS = @"#version 330
in vec2 fragTexCoord;
uniform sampler2D texture0;
uniform vec2 dir;
out vec4 finalColor;
void main(){
    vec3 c = texture(texture0, fragTexCoord).rgb * 0.2270270270;
    c += texture(texture0, fragTexCoord + dir * 1.3846153846).rgb * 0.3162162162;
    c += texture(texture0, fragTexCoord - dir * 1.3846153846).rgb * 0.3162162162;
    c += texture(texture0, fragTexCoord + dir * 3.2307692308).rgb * 0.0702702703;
    c += texture(texture0, fragTexCoord - dir * 3.2307692308).rgb * 0.0702702703;
    finalColor = vec4(c, 1.0);
}";

    public const string SsaoFS = @"#version 330
in vec2 fragTexCoord;
uniform sampler2D depthTex;
uniform vec2 proj;
uniform float nearP;
uniform float farP;
uniform vec2 texel;
uniform float radius;
uniform int samples;
out vec4 finalColor;
float linZ(vec2 uv){ float d = texture(depthTex, uv).r; float z = d * 2.0 - 1.0; return (2.0 * nearP * farP) / (farP + nearP - z * (farP - nearP)); }
vec3 viewPos(vec2 uv){ float z = linZ(uv); vec2 n = uv * 2.0 - 1.0; return vec3(n.x * proj.x * z, n.y * proj.y * z, -z); }
float hash(vec2 p){ vec3 p3 = fract(vec3(p.xyx) * 0.1031); p3 += dot(p3, p3.yzx + 33.33); return fract((p3.x + p3.y) * p3.z); }
void main(){
    vec2 uv = fragTexCoord;
    if (texture(depthTex, uv).r >= 0.99999) { finalColor = vec4(1.0); return; }
    vec3 P = viewPos(uv);
    vec3 N = normalize(cross(viewPos(uv + vec2(texel.x, 0.0)) - P, viewPos(uv + vec2(0.0, texel.y)) - P));
    if (dot(N, -P) < 0.0) N = -N;
    float r = radius * clamp(-P.z / 120.0, 0.6, 3.0);
    float a0 = hash(uv * 1000.0) * 6.2831;
    vec3 T = normalize(cross(N, abs(N.y) < 0.9 ? vec3(0, 1, 0) : vec3(1, 0, 0)));
    vec3 Bv = cross(N, T);
    float occ = 0.0;
    int n = clamp(samples, 4, 16);
    for (int i = 0; i < 16; i++) {
        if (i >= n) break;
        float fi = float(i) + 0.5;
        float ang = a0 + fi * 2.39996;
        float len = sqrt(fi / float(n));
        float h = fract(fi * 0.618 + a0) * 0.9 + 0.1;
        vec3 dir = normalize(T * cos(ang) * len + Bv * sin(ang) * len + N * h);
        vec3 S = P + dir * r * mix(0.2, 1.0, fi / float(n));
        vec2 suv = (S.xy / (-S.z)) / proj * 0.5 + 0.5;
        if (suv.x < 0.0 || suv.x > 1.0 || suv.y < 0.0 || suv.y > 1.0) continue;
        float sz = linZ(suv);
        float range = smoothstep(0.0, 1.0, r / max(abs(-P.z - sz), 1e-3));
        occ += (sz < -S.z - 0.4 ? 1.0 : 0.0) * range;
    }
    float ao = 1.0 - occ / float(n);
    finalColor = vec4(vec3(pow(clamp(ao, 0.0, 1.0), 1.6)), 1.0);
}";

    public const string AoBlurFS = @"#version 330
in vec2 fragTexCoord;
uniform sampler2D texture0;
uniform vec2 texel;
out vec4 finalColor;
void main(){
    float s = 0.0;
    for (int x = -2; x <= 1; x++) for (int y = -2; y <= 1; y++) s += texture(texture0, fragTexCoord + (vec2(x, y) + 0.5) * texel).r;
    finalColor = vec4(vec3(s / 16.0), 1.0);
}";

    public const string RaysFS = @"#version 330
in vec2 fragTexCoord;
uniform sampler2D texture0;
uniform sampler2D depthTex;
uniform vec2 sunUV;
uniform vec3 tint;
uniform float vis;
out vec4 finalColor;
float hash(vec2 p){ vec3 p3 = fract(vec3(p.xyx) * 0.1031); p3 += dot(p3, p3.yzx + 33.33); return fract((p3.x + p3.y) * p3.z); }
void main(){
    vec2 uv = fragTexCoord;
    vec2 delta = (uv - sunUV) * (0.9 / 56.0);
    uv -= delta * hash(uv * 800.0);
    float illum = 1.0;
    vec3 acc = vec3(0.0);
    for (int i = 0; i < 56; i++) {
        uv -= delta;
        float sky = step(0.99999, texture(depthTex, uv).r);
        vec3 c = texture(texture0, uv).rgb;
        acc += sky * min(c, vec3(3.0)) * illum;
        illum *= 0.968;
    }
    finalColor = vec4(acc / 56.0 * tint * vis, 1.0);
}";

    public const string CompositeFS = @"#version 330
in vec2 fragTexCoord;
uniform sampler2D texture0;
uniform sampler2D bloomTex;
uniform sampler2D aoTex;
uniform sampler2D raysTex;
uniform float aoAmt;
uniform float raysAmt;
uniform float bloomAmt;
uniform float aberration;
uniform float vignette;
uniform float damage;
uniform float letterbox;
uniform float time;
uniform float saturation;
uniform float exposure;
uniform vec3 tint;
uniform vec2 texel;
uniform float lowQ;
out vec4 finalColor;
float hash(vec2 p){ return fract(sin(dot(p, vec2(12.9898, 78.233))) * 43758.5453); }
vec3 tm(vec3 x){ x *= exposure; return clamp((x * (2.51 * x + 0.03)) / (x * (2.43 * x + 0.59) + 0.14), 0.0, 1.0); }
float lum(vec3 c){ return dot(tm(c), vec3(0.299, 0.587, 0.114)); }
vec3 fxaa(vec2 uv){
    vec3 cM = texture(texture0, uv).rgb;
    float lNW = lum(texture(texture0, uv + vec2(-1.0,-1.0)*texel).rgb);
    float lNE = lum(texture(texture0, uv + vec2( 1.0,-1.0)*texel).rgb);
    float lSW = lum(texture(texture0, uv + vec2(-1.0, 1.0)*texel).rgb);
    float lSE = lum(texture(texture0, uv + vec2( 1.0, 1.0)*texel).rgb);
    float lM = lum(cM);
    float lMin = min(lM, min(min(lNW, lNE), min(lSW, lSE)));
    float lMax = max(lM, max(max(lNW, lNE), max(lSW, lSE)));
    if (lMax - lMin < max(0.04, lMax * 0.125)) return cM;
    vec2 dir = vec2(-((lNW + lNE) - (lSW + lSE)), (lNW + lSW) - (lNE + lSE));
    float red = max((lNW + lNE + lSW + lSE) * 0.03125, 1.0/128.0);
    float rcp = 1.0 / (min(abs(dir.x), abs(dir.y)) + red);
    dir = clamp(dir * rcp, -8.0, 8.0) * texel;
    vec3 A = 0.5 * (texture(texture0, uv + dir * (1.0/3.0 - 0.5)).rgb + texture(texture0, uv + dir * (2.0/3.0 - 0.5)).rgb);
    vec3 B = A * 0.5 + 0.25 * (texture(texture0, uv - dir * 0.5).rgb + texture(texture0, uv + dir * 0.5).rgb);
    float lB = lum(B);
    return (lB < lMin || lB > lMax) ? A : B;
}
void main(){
    vec2 uv = fragTexCoord;
    vec2 cc = uv - 0.5;
    float r2 = dot(cc, cc);
    vec2 off = cc * aberration * (0.004 + r2 * 0.02);
    vec3 c = lowQ > 0.5 ? texture(texture0, uv).rgb : fxaa(uv);
    if (aberration > 0.01) {
        c.r = mix(c.r, texture(texture0, uv + off).r, 0.85);
        c.b = mix(c.b, texture(texture0, uv - off).b, 0.85);
    }
    if (aoAmt > 0.0) c *= mix(1.0, texture(aoTex, uv).r, aoAmt);
    c += texture(bloomTex, uv).rgb * bloomAmt;
    if (raysAmt > 0.0) c += texture(raysTex, uv).rgb * 0.6 * raysAmt;
    c = tm(c * 1.3);
    float l = dot(c, vec3(0.299, 0.587, 0.114));
    c = mix(vec3(l), c, saturation);
    c *= tint;
    c *= 1.0 - vignette * smoothstep(0.15, 0.85, r2 * 2.2);
    c = mix(c, vec3(0.6, 0.02, 0.02), damage * smoothstep(0.1, 0.6, r2 * 2.5));
    c += (hash(uv * 900.0 + fract(time) * 37.0) - 0.5) * 0.018;
    float lb = letterbox * 0.12;
    if (uv.y < lb || uv.y > 1.0 - lb) c = vec3(0.0);
    finalColor = vec4(clamp(c, 0.0, 1.0), 1.0);
}";
}
