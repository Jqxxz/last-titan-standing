namespace LastTitan;

/// <summary>GLSL sources. The world shader is instanced; each instance packs colour, material type,
/// emission and an extra parameter into the bottom row of its transform matrix.</summary>
public static class Shaders
{
    // Material types
    public const int Plain = 0, Building = 1, Emissive = 2, Skin = 3, Metal = 4, Water = 5, Ground = 6, Sky = 7, Rubble = 8, Foliage = 9;

    public const string WorldVS = @"#version 330
in vec3 vertexPosition;
in vec3 vertexNormal;
in mat4 instanceTransform;
uniform mat4 mvp;
uniform float time;
out vec3 fragPos;
out vec3 fragNormal;
out vec3 vOrigin;
out vec3 vScale;
out vec3 vLocal;
flat out vec4 vData;
void main(){
    mat4 M = instanceTransform;
    vData = vec4(M[0][3], M[1][3], M[2][3], M[3][3]);
    M[0][3] = 0.0; M[1][3] = 0.0; M[2][3] = 0.0; M[3][3] = 1.0;
    vec4 wp = M * vec4(vertexPosition, 1.0);
    int type = int(vData.y + 0.5);
    vec3 n = normalize(transpose(inverse(mat3(M))) * vertexNormal);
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
    vLocal = vertexPosition;
    gl_Position = mvp * wp;
}";

    public const string WorldFS = @"#version 330
in vec3 fragPos;
in vec3 fragNormal;
in vec3 vOrigin;
in vec3 vScale;
in vec3 vLocal;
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

float hash(vec2 p){ vec3 p3 = fract(vec3(p.xyx) * 0.1031); p3 += dot(p3, p3.yzx + 33.33); return fract((p3.x + p3.y) * p3.z); }
float hash3(vec3 p){ return fract(sin(dot(p, vec3(127.1, 311.7, 74.7))) * 43758.5453); }
float noise(vec3 p){
    vec3 i = floor(p); vec3 f = fract(p); f = f*f*(3.0-2.0*f);
    float a = mix(mix(hash3(i), hash3(i+vec3(1,0,0)), f.x), mix(hash3(i+vec3(0,1,0)), hash3(i+vec3(1,1,0)), f.x), f.y);
    float b = mix(mix(hash3(i+vec3(0,0,1)), hash3(i+vec3(1,0,1)), f.x), mix(hash3(i+vec3(0,1,1)), hash3(i+vec3(1,1,1)), f.x), f.y);
    return mix(a, b, f.z);
}
float fbm(vec3 p){ float v=0.0, a=0.5; for(int i=0;i<4;i++){ v+=a*noise(p); p*=2.03; a*=0.5; } return v; }

vec3 skyColor(vec3 d){
    float h = d.y;
    vec3 horizon = vec3(0.95, 0.42, 0.22);
    vec3 mid = vec3(0.36, 0.16, 0.30);
    vec3 zen = vec3(0.025, 0.035, 0.09);
    vec3 c = mix(horizon, mid, smoothstep(0.0, 0.18, h));
    c = mix(c, zen, smoothstep(0.15, 0.7, h));
    float s = max(dot(d, sunDir), 0.0);
    c += sunCol * (pow(s, 600.0) * 6.0 + pow(s, 24.0) * 0.45 + pow(s, 4.0) * 0.12);
    if (h > 0.0) {
        vec2 uv = d.xz / (h + 0.12);
        float cl = fbm(vec3(uv * 1.6 + vec2(time * 0.01, 0.0), 0.0));
        float cm = smoothstep(0.5, 0.78, cl) * smoothstep(0.0, 0.25, h);
        vec3 cloudCol = mix(vec3(0.12, 0.07, 0.1), sunCol * 0.55, pow(s, 3.0) * 0.8 + 0.1);
        c = mix(c, cloudCol, cm * 0.75);
        float st = step(0.9975, hash(floor(d.xz / (h + 0.05) * 300.0)));
        c += vec3(st) * smoothstep(0.3, 0.8, h) * (1.0 - cm);
    } else {
        c = mix(fogCol, horizon * 0.6, exp(h * 12.0));
    }
    return c;
}

void main(){
    int pc = int(vData.x + 0.5);
    vec3 base = vec3(float((pc >> 16) & 255), float((pc >> 8) & 255), float(pc & 255)) / 255.0;
    int type = int(vData.y + 0.5);
    float emi = vData.z;
    float extra = vData.w;
    vec3 N = normalize(fragNormal);
    vec3 toView = viewPos - fragPos;
    float dist = length(toView);
    vec3 V = toView / max(dist, 0.001);

    if (type == 7) { finalColor = vec4(skyColor(normalize(fragPos - viewPos)) + flash * 0.25, 1.0); return; }
    if (type == 2) {
        vec3 c = base * emi;
        float fo = 1.0 - exp(-pow(dist * fogDen * 0.6, 1.3));
        finalColor = vec4(mix(c, fogCol, fo * 0.7), 1.0);
        return;
    }

    vec3 albedo = base;
    vec3 emissive = vec3(0.0);
    float specK = 0.15, shin = 24.0, rimK = 0.0;

    if (type == 1) {
        // Building facade with procedural windows. extra = building seed 0..1
        float seed = extra;
        int style = int(floor(fract(seed * 7.13) * 4.0));
        if (abs(N.y) > 0.5) {
            albedo *= 0.55 + 0.15 * noise(fragPos * 0.4);
            if (N.y < 0.0) albedo *= 0.4;
        } else {
            float u = abs(N.x) > 0.5 ? fragPos.z : fragPos.x;
            float v = fragPos.y;
            vec2 cs = style == 1 ? vec2(2.6, 3.6) : (style == 2 ? vec2(4.2, 3.8) : vec2(3.2, 3.6));
            vec2 cell = floor(vec2(u, v) / cs);
            vec2 f = fract(vec2(u, v) / cs);
            float m;
            if (style == 1) m = step(0.08, f.x) * step(0.2, f.y) * step(f.y, 0.92);
            else if (style == 2) m = step(0.3, f.x) * step(f.x, 0.7) * step(0.35, f.y) * step(f.y, 0.8);
            else if (style == 3) m = step(0.12, f.x) * step(f.x, 0.55) * step(0.1, f.y);
            else m = step(0.18, f.x) * step(f.x, 0.82) * step(0.25, f.y) * step(f.y, 0.85);
            float aa = smoothstep(0.25, 0.9, max(fwidth(u / cs.x), fwidth(v / cs.y)) * 2.5);
            float face = abs(N.x) > 0.5 ? (N.x > 0.0 ? 1.0 : 2.0) : (N.z > 0.0 ? 3.0 : 4.0);
            float lit = step(0.58 + 0.12 * fract(seed * 3.7), hash(cell + vec2(floor(seed * 911.0), face * 57.0)));
            vec3 warm = mix(vec3(1.0, 0.72, 0.38), vec3(0.65, 0.82, 1.0), step(0.75, hash(cell * 1.7 + vec2(face * 13.0, floor(seed * 97.0)))));
            vec3 glass = mix(vec3(0.05, 0.07, 0.1), skyAmb * 0.6, 0.5);
            vec3 winCol = mix(glass, warm * 1.15, lit);
            float mm = mix(m, 0.5, aa);
            vec3 winAvg = mix(glass, warm * 1.15, 0.33);
            vec3 wc = mix(winCol, winAvg, aa);
            if (v < 0.8) mm = 0.0;
            albedo = mix(albedo * (0.8 + 0.2 * noise(fragPos * 0.3)), wc * 0.25, mm);
            emissive += wc * mm * mix(lit, 0.33, aa) * 0.95;
            specK = mix(0.1, 0.8, mm); shin = 64.0;
        }
    } else if (type == 3) {
        // Titan skin: scales, ridges, glowing veins (extra = vein intensity)
        float n1 = noise(fragPos * 1.6);
        float n2 = noise(fragPos * 3.4 + 7.0);
        float big = noise(fragPos * 0.25);
        float ridge = 1.0 - abs(noise(fragPos * 0.9 + 3.0) * 2.0 - 1.0);
        float scales = n1 * 0.6 + n2 * 0.4;
        albedo *= 0.72 + 0.38 * scales + 0.2 * (big - 0.5) - 0.18 * smoothstep(0.75, 1.0, ridge);
        N = normalize(N + (vec3(noise(fragPos*1.5), noise(fragPos*1.5+11.0), noise(fragPos*1.5+23.0)) - 0.5) * 0.6);
        float vein = 1.0 - smoothstep(0.0, 0.045, abs(noise(fragPos * 0.17) - 0.5));
        emissive += veinCol * vein * extra * (0.8 + 0.2 * sin(time * 3.0 + fragPos.y * 0.2));
        specK = 0.3; shin = 18.0; rimK = 0.55;
    } else if (type == 4) {
        float camo = noise(fragPos * 0.35);
        albedo *= 0.75 + 0.4 * camo;
        specK = 0.5; shin = 40.0;
    } else if (type == 5) {
        vec3 nn = normalize(N + vec3(noise(fragPos*0.12 + time*0.3) - 0.5, 0.0, noise(fragPos*0.12 - time*0.25 + 5.0) - 0.5) * 0.35);
        vec3 R = reflect(-V, nn);
        float fres = 0.04 + 0.96 * pow(1.0 - max(dot(nn, V), 0.0), 5.0);
        vec3 deep = vec3(0.01, 0.045, 0.06);
        vec3 refl = skyColor(normalize(vec3(R.x, abs(R.y), R.z)));
        vec3 c = mix(deep + skyAmb * 0.05, refl, fres * 0.9);
        c += sunCol * pow(max(dot(R, sunDir), 0.0), 300.0) * 3.0;
        for (int i = 0; i < lCount; i++) {
            vec3 L = lPos[i].xyz - fragPos; float d = length(L);
            float att = pow(clamp(1.0 - d / (lPos[i].w * 1.6), 0.0, 1.0), 2.0);
            c += lCol[i].rgb * att * (0.25 + pow(max(dot(R, L / d), 0.0), 40.0) * 2.0);
        }
        float fo = 1.0 - exp(-pow(dist * fogDen, 1.25));
        finalColor = vec4(mix(c, fogCol, fo), 1.0);
        return;
    } else if (type == 6) {
        // Terrain: city streets inside the grid, sand, grass and rock outside
        vec3 p = fragPos;
        float slope = 1.0 - N.y;
        vec3 grass = mix(vec3(0.16, 0.2, 0.09), vec3(0.24, 0.23, 0.12), noise(p * 0.02));
        vec3 rock = vec3(0.3, 0.27, 0.25) * (0.7 + 0.5 * noise(p * 0.08));
        vec3 sand = vec3(0.52, 0.45, 0.33) * (0.85 + 0.2 * noise(p * 0.1));
        vec3 c = mix(grass, rock, smoothstep(0.25, 0.55, slope));
        c = mix(sand, c, smoothstep(-6.0, 3.0, p.y + (p.x < -700.0 ? 0.0 : 8.0)));
        if (abs(p.x) < 714.0 && abs(p.z) < 714.0 && abs(p.y) < 0.6) {
            vec2 l = mod(p.xz + 700.0, 140.0);
            vec2 dl = min(l, 140.0 - l);
            float roadX = step(dl.x, 14.0), roadZ = step(dl.y, 14.0);
            float road = max(roadX, roadZ);
            float side = max(step(dl.x, 18.0), step(dl.y, 18.0)) - road;
            vec3 asphalt = vec3(0.07, 0.07, 0.075) * (0.8 + 0.4 * noise(p * 0.5));
            vec3 walk = vec3(0.3, 0.29, 0.28) * (0.85 + 0.2 * noise(p));
            vec3 plaza = vec3(0.2, 0.19, 0.18) * (0.8 + 0.3 * noise(p * 0.2));
            c = plaza;
            c = mix(c, walk, side);
            c = mix(c, asphalt, road);
            float dashX = roadX * (1.0 - roadZ) * step(dl.x, 0.35) * step(0.5, fract(p.z / 12.0));
            float dashZ = roadZ * (1.0 - roadX) * step(dl.y, 0.35) * step(0.5, fract(p.x / 12.0));
            emissive += vec3(0.9, 0.65, 0.15) * max(dashX, dashZ) * 0.35;
            c = mix(c, vec3(0.7, 0.55, 0.15), max(dashX, dashZ));
            specK = road * 0.35; shin = 30.0;
        }
        albedo = c * base;
    } else if (type == 8) {
        albedo *= 0.5 + 0.6 * noise(fragPos * 0.6);
        specK = 0.05;
    } else if (type == 9) {
        albedo *= 0.65 + 0.6 * noise(fragPos * 0.8);
        specK = 0.05;
    }

    // Lighting
    float ndl = max(dot(N, sunDir), 0.0);
    vec3 H = normalize(sunDir + V);
    vec3 col = albedo * (sunCol * ndl + mix(groundAmb, skyAmb, N.y * 0.5 + 0.5));
    col += sunCol * specK * pow(max(dot(N, H), 0.0), shin) * ndl;
    for (int i = 0; i < lCount; i++) {
        vec3 L = lPos[i].xyz - fragPos; float d = length(L);
        float att = pow(clamp(1.0 - d / lPos[i].w, 0.0, 1.0), 2.0);
        if (att <= 0.0) continue;
        L /= d;
        float nl = max(dot(N, L), 0.0) * 0.85 + 0.15;
        col += albedo * lCol[i].rgb * nl * att;
        col += lCol[i].rgb * specK * pow(max(dot(N, normalize(L + V)), 0.0), shin) * att;
    }
    float rim = pow(1.0 - max(dot(N, V), 0.0), 3.0);
    col += rim * rimK * (sunCol * 0.35 + skyAmb * 0.6);
    col += emissive + base * emi;
    col += albedo * flash * 0.6;
    float fo = 1.0 - exp(-pow(dist * fogDen, 1.25));
    float hf = exp(-max(fragPos.y, 0.0) * 0.0025);
    col = mix(col, fogCol, clamp(fo * mix(0.75, 1.0, hf), 0.0, 1.0));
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
    float k = smoothstep(threshold, 1.0, l);
    finalColor = vec4(c * k, 1.0);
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

    public const string CompositeFS = @"#version 330
in vec2 fragTexCoord;
uniform sampler2D texture0;
uniform sampler2D bloomTex;
uniform float bloomAmt;
uniform float aberration;
uniform float vignette;
uniform float damage;
uniform float letterbox;
uniform float time;
uniform float saturation;
uniform float exposure;
uniform vec3 tint;
out vec4 finalColor;
uniform vec2 texel;
float hash(vec2 p){ return fract(sin(dot(p, vec2(12.9898, 78.233))) * 43758.5453); }
vec3 fxaa(vec2 uv){
    vec3 L = vec3(0.299, 0.587, 0.114);
    vec3 cM = texture(texture0, uv).rgb;
    float lNW = dot(texture(texture0, uv + vec2(-1.0,-1.0)*texel).rgb, L);
    float lNE = dot(texture(texture0, uv + vec2( 1.0,-1.0)*texel).rgb, L);
    float lSW = dot(texture(texture0, uv + vec2(-1.0, 1.0)*texel).rgb, L);
    float lSE = dot(texture(texture0, uv + vec2( 1.0, 1.0)*texel).rgb, L);
    float lM = dot(cM, L);
    float lMin = min(lM, min(min(lNW, lNE), min(lSW, lSE)));
    float lMax = max(lM, max(max(lNW, lNE), max(lSW, lSE)));
    if (lMax - lMin < max(0.04, lMax * 0.125)) return cM;
    vec2 dir = vec2(-((lNW + lNE) - (lSW + lSE)), (lNW + lSW) - (lNE + lSE));
    float red = max((lNW + lNE + lSW + lSE) * 0.03125, 1.0/128.0);
    float rcp = 1.0 / (min(abs(dir.x), abs(dir.y)) + red);
    dir = clamp(dir * rcp, -8.0, 8.0) * texel;
    vec3 A = 0.5 * (texture(texture0, uv + dir * (1.0/3.0 - 0.5)).rgb + texture(texture0, uv + dir * (2.0/3.0 - 0.5)).rgb);
    vec3 B = A * 0.5 + 0.25 * (texture(texture0, uv - dir * 0.5).rgb + texture(texture0, uv + dir * 0.5).rgb);
    float lB = dot(B, L);
    return (lB < lMin || lB > lMax) ? A : B;
}
void main(){
    vec2 uv = fragTexCoord;
    vec2 cc = uv - 0.5;
    float r2 = dot(cc, cc);
    vec2 off = cc * aberration * (0.004 + r2 * 0.02);
    vec3 c = fxaa(uv);
    if (aberration > 0.01) {
        c.r = mix(c.r, texture(texture0, uv + off).r, 0.85);
        c.b = mix(c.b, texture(texture0, uv - off).b, 0.85);
    }
    vec3 b = texture(bloomTex, uv).rgb;
    c += b * bloomAmt;
    c *= exposure;
    c = c / (1.0 + c * 0.15);
    float l = dot(c, vec3(0.299, 0.587, 0.114));
    c = mix(vec3(l), c, saturation);
    c = (c - 0.5) * 1.08 + 0.5;
    c *= tint;
    c *= 1.0 - vignette * smoothstep(0.15, 0.85, r2 * 2.2);
    c = mix(c, vec3(0.6, 0.02, 0.02), damage * smoothstep(0.1, 0.6, r2 * 2.5));
    c += (hash(uv * 900.0 + fract(time) * 37.0) - 0.5) * 0.025;
    float lb = letterbox * 0.12;
    if (uv.y < lb || uv.y > 1.0 - lb) c = vec3(0.0);
    finalColor = vec4(clamp(c, 0.0, 1.0), 1.0);
}";
}
