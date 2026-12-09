// Calradia World Engine: a living sky (tools/design/OWN_SKY.md route A). Compiled by the engine in place of skybox.rs for our
// sky material only (OwnSky's D3DCompileFromFile hook, as if this file sat in Shaders/Sources), so the includes below are
// the game's own headers. Everything it draws comes from the engine's per-frame constants:
//   - the sky colour: single scattering (Rayleigh + Mie) through a spherical atmosphere at the live sun
//     (g_sun_direction, intensity from g_sun_color), so dawn, noon, dusk and twilight come out of one model;
//   - the clouds: a layer H metres up whose density at each point is the ground's own cloud shadow
//     (shadow_functions.rsh compute_cloud_shadow_at: global_cloud_shadow_texture, cloud_shadow_scale and _speed, the
//     wind, g_time_var) at the ground point the sun projects it to, so every cloud's shadow lies under it, and the
//     weather's cloud_shadow_amount and _contrast are its cover; lit from the sun with a forward-scattering silver lining;
//   - the sun disc: native's (the sun texture, slot 4), hidden by the clouds in front of it;
//   - the night (v10, sky_own_night): stars on the celestial sphere turned by the sidereal angle, the Milky Way, the moon
//     lit by the real sun (its own phase), the moonlit air and a base glow at native's night level; with it off, native's
//     own sky texture (slot 0, the atmosphere's skybox: stars) faded in as the light goes;
//   - v12 (run s_night2): the stars, the Milky Way and the moon after native's sky fog, in units of the fogged sky (flag 8);
//   - v11 (run s_night1): the look direction from the render position (the screen's own; the fog position's carries the
//     skybox's scale), native's moon picture lit by the real sun in place of native's phaseless flare-moon, stars at least
//     ~1.2 px wide for TAA, the clouds' ray-march jitter turning each frame (flags in texel (0, 0).a);
//   - the haze: native's aerial perspective on top (apply_advanced_fog_sky).
// Parameters: texture slot 1 (diffuse2), a 5 x 1 RGBA8 texture OwnSky.ParamTexture makes when they change (the engine
// rewrites the mesh's vector arguments on its own; the layout is there); the sidereal angle in mesh vector argument 2 .x.

#include "../shader_configuration.h"

#ifndef Vertex_shader_output_type
#define Vertex_shader_output_type VS_OUTPUT_SKYBOX
#endif

#include "definitions.rsh"
#include "modular_struct_definitions.rsh"
#include "skybox.rsh"

#if VERTEX_SHADER
VS_OUTPUT_SKYBOX main_vs(RGL_VS_INPUT In)
{
	return vs_skybox(In);
}
#endif

#if PIXEL_SHADER

static const float CWE_R_EARTH = 6360e3;
static const float CWE_R_ATMO = 6420e3;
static const float3 CWE_BETA_R = float3(5.8e-6, 13.5e-6, 33.1e-6);
static const float CWE_BETA_M = 10e-6;   // v2: clearer air (21e-6 read pale, run 20261107_005219)
static const float CWE_H_R = 7994.0;
static const float CWE_H_M = 1200.0;
static const float CWE_G_M = 0.76;
// v3: ozone absorbs in the Rayleigh layer (Chappuis band): without it twilight's zenith turned green-teal (run 20261107_011441).
static const float3 CWE_BETA_O = float3(0.650e-6, 1.881e-6, 0.085e-6);
static const float CWE_PI = 3.14159265;

// Distance along d from o (inside the sphere) to the sphere of radius r; negative when it misses.
float cwe_ray_sphere_far(float3 o, float3 d, float r)
{
	float b = dot(o, d);
	float c = dot(o, o) - r * r;
	float h = b * b - c;
	if (h < 0) return -1;
	return -b + sqrt(h);
}

float cwe_ray_sphere_near(float3 o, float3 d, float r)
{
	float b = dot(o, d);
	float c = dot(o, o) - r * r;
	float h = b * b - c;
	if (h < 0) return -1;
	return -b - sqrt(h);
}

// Optical depth (Rayleigh, Mie) from p toward the sun to the top of the atmosphere; huge when the ground is in the way.
float2 cwe_light_depth(float3 p, float3 s)
{
	if (cwe_ray_sphere_near(p, s, CWE_R_EARTH) > 0) return float2(1e9, 1e9);
	float len = cwe_ray_sphere_far(p, s, CWE_R_ATMO);
	const int N = 6;
	float ds = len / N;
	float2 od = 0;
	[unroll]
	for (int i = 0; i < N; i++)
	{
		float h = length(p + s * (ds * (i + 0.5))) - CWE_R_EARTH;
		od += exp(-h / float2(CWE_H_R, CWE_H_M)) * ds;
	}
	return od;
}

// Single-scattered sky radiance along d for a sun of unit irradiance toward s, and the transmittance to the sun
// (the sun's colour where the camera stands).
float3 cwe_scatter(float3 d, float3 s, out float3 sun_transmittance)
{
	float3 o = float3(0, 0, CWE_R_EARTH + max(g_camera_position.z, 0) + 2);
	float tmax = cwe_ray_sphere_far(o, d, CWE_R_ATMO);
	float tg = cwe_ray_sphere_near(o, d, CWE_R_EARTH);
	if (tg > 0) tmax = tg;
	const int N = 16;
	float ds = tmax / N;
	float2 od_view = 0;
	float3 sum_r = 0, sum_m = 0;
	[loop]
	for (int i = 0; i < N; i++)
	{
		float3 p = o + d * (ds * (i + 0.5));
		float h = length(p) - CWE_R_EARTH;
		float2 dens = exp(-h / float2(CWE_H_R, CWE_H_M)) * ds;
		od_view += dens;
		float2 od_light = cwe_light_depth(p, s);
		float3 tau = (CWE_BETA_R + CWE_BETA_O) * (od_view.x + od_light.x) + CWE_BETA_M * 1.1 * (od_view.y + od_light.y);
		float3 att = exp(-tau);
		sum_r += dens.x * att;
		sum_m += dens.y * att;
	}
	float2 od_sun = cwe_light_depth(o, s);
	sun_transmittance = exp(-((CWE_BETA_R + CWE_BETA_O) * od_sun.x + CWE_BETA_M * 1.1 * od_sun.y));
	float mu = dot(d, s);
	float phase_r = 3.0 / (16.0 * CWE_PI) * (1 + mu * mu);
	float g2 = CWE_G_M * CWE_G_M;
	float phase_m = 3.0 / (8.0 * CWE_PI) * ((1 - g2) * (1 + mu * mu)) / ((2 + g2) * pow(max(1 + g2 - 2 * CWE_G_M * mu, 1e-4), 1.5));
	return sum_r * CWE_BETA_R * phase_r + sum_m * CWE_BETA_M * phase_m;
}

// The ground's cloud shadow (1 = lit) at a ground point, exactly as compute_cloud_shadow_at computes it.
float cwe_cloud_shadow_at_ground(float2 ground_xy)
{
	float2 uv = ground_xy * 0.01 * cloud_shadow_scale * 0.6f + normalize(-g_global_wind_direction.xy + 1e-6) * cloud_shadow_speed * g_time_var * 0.07f * cloud_shadow_scale;
	float t = global_cloud_shadow_texture.SampleLevel(linear_sampler, uv, 0).x;
	return saturate(((t - 0.5) * cloud_shadow_contrast) + (1.0 - cloud_shadow_amount));
}

// Cloud density (0 clear .. 1 thick) at a point of the cloud layer, from the shadow field at the ground point the sun
// projects it to. v3: the cloud starts exactly where its shadow starts (t = 0.5 + amount / contrast) but thickens over
// a ramp twice as wide as the shadow's, so the clouds read soft rather than cut out.
float cwe_cloud_density(float2 cloud_xy, float3 s, float height)
{
	float2 ground_xy = cloud_xy - s.xy / max(s.z, 0.12) * height;
	float2 uv = ground_xy * 0.01 * cloud_shadow_scale * 0.6f + normalize(-g_global_wind_direction.xy + 1e-6) * cloud_shadow_speed * g_time_var * 0.07f * cloud_shadow_scale;
	float t = global_cloud_shadow_texture.SampleLevel(linear_sampler, uv, 0).x;
	float c = max(cloud_shadow_contrast, 0.5);
	float edge = 0.5 + cloud_shadow_amount / c;
	return saturate((edge - t) * c * 0.5);
}

// Value noise and fbm for the clouds' own detail (the cloud-shadow texture is soft blobs; real cumulus edges are not).
float cwe_hash(float2 p)
{
	p = frac(p * float2(123.34, 456.21));
	p += dot(p, p + 45.32);
	return frac(p.x * p.y);
}

float cwe_noise(float2 p)
{
	float2 i = floor(p), f = frac(p);
	f = f * f * (3 - 2 * f);
	float a = cwe_hash(i), b = cwe_hash(i + float2(1, 0)), c = cwe_hash(i + float2(0, 1)), d = cwe_hash(i + float2(1, 1));
	return lerp(lerp(a, b, f.x), lerp(c, d, f.x), f.y);
}

float cwe_fbm(float2 p)
{
	float v = 0, a = 0.5;
	[unroll]
	for (int i = 0; i < 4; i++)
	{
		v += a * cwe_noise(p);
		p = p * 2.07 + float2(13.1, 7.7);
		a *= 0.5;
	}
	return v;
}

// ---- v4: volumetric cumulus ----
float cwe_hash3(float3 p)
{
	p = frac(p * 0.3183099 + 0.1);
	p *= 17.0;
	return frac(p.x * p.y * p.z * (p.x + p.y + p.z));
}

float cwe_noise3(float3 x)
{
	float3 i = floor(x), f = frac(x);
	f = f * f * (3 - 2 * f);
	return lerp(lerp(lerp(cwe_hash3(i), cwe_hash3(i + float3(1, 0, 0)), f.x), lerp(cwe_hash3(i + float3(0, 1, 0)), cwe_hash3(i + float3(1, 1, 0)), f.x), f.y),
	            lerp(lerp(cwe_hash3(i + float3(0, 0, 1)), cwe_hash3(i + float3(1, 0, 1)), f.x), lerp(cwe_hash3(i + float3(0, 1, 1)), cwe_hash3(i + float3(1, 1, 1)), f.x), f.y), f.z);
}

float cwe_fbm3(float3 p)
{
	return 0.57 * cwe_noise3(p) + 0.29 * cwe_noise3(p * 2.03 + 11.7) + 0.14 * cwe_noise3(p * 4.11 + 3.1);
}

// Coverage (0..1) of the column over a point: the ground's own cloud-shadow field at the ground point the sun projects
// the cloud's mean shadow-casting height to (so each cloud's shadow is the engine's shadow under it), starting where the
// shadow starts (t = 0.5 + amount / contrast) and thickening a little more gently than the shadow does.
float cwe_coverage(float2 xy, float3 s, float shadow_height)
{
	float2 ground_xy = xy - s.xy / max(s.z, 0.12) * shadow_height;
	float2 uv = ground_xy * 0.01 * cloud_shadow_scale * 0.6f + normalize(-g_global_wind_direction.xy + 1e-6) * cloud_shadow_speed * g_time_var * 0.07f * cloud_shadow_scale;
	float t = global_cloud_shadow_texture.SampleLevel(linear_sampler, uv, 0).x;
	// v16 (sky_own_shadow_preset): the drawn cover from the parameter texture, so the block's two fields can stay the preset's own
	// for the ground's sun. Off (or an older DLL's 6-texel texture: the load reads 0): the block's, as before.
	float4 prm6 = diffuse2_texture.Load(int3(6, 0, 0));
	float amount = prm6.a > 0.5 ? prm6.r : cloud_shadow_amount;
	float c = max(prm6.a > 0.5 ? prm6.g * 8.0 : cloud_shadow_contrast, 0.5);
	return saturate((0.5 + amount / c - t) * c);
}

// v5: the cloud noise volume (CloudNoise.cs: 64^3, tiling, 8 x 8 slices of 66 x 66 with wrapped borders in a 528 x 528
// texture in slot 2): r = Perlin-Worley base shape, g = Worley detail. p in volume tiles (1 = one repeat).
float4 cwe_noise_vol(float3 p)
{
	p = frac(p);
	float z = p.z * 64.0 - 0.5;
	float z0 = floor(z);
	float fz = z - z0;
	float s0 = fmod(z0 + 64.0, 64.0), s1 = fmod(z0 + 65.0, 64.0);
	float2 inner = (1.0 + p.xy * 64.0) / 528.0;
	float2 uv0 = float2(fmod(s0, 8.0), floor(s0 / 8.0)) * (66.0 / 528.0) + inner;
	float2 uv1 = float2(fmod(s1, 8.0), floor(s1 / 8.0)) * (66.0 / 528.0) + inner;
	return lerp(normal_texture.SampleLevel(linear_clamp_sampler, uv0, 0), normal_texture.SampleLevel(linear_clamp_sampler, uv1, 0), fz);
}

// Density at a point of the cloud slab (p.z = height above the eye). The weather map is the ground's cloud-shadow field
// (where the clouds are, so each shadow lies under its cloud); the shape is the noise volume's Perlin-Worley under a
// cumulus height gradient, cut by the coverage (Schneider's remap: thin cover keeps only the noise's peaks), then eroded
// at the edges by Worley detail. Both noises drift with the field's own wind rate; the detail also evolves slowly.
float cwe_cloud_volume(float3 p, float3 s, float base, float thick, float3 drift, bool detail)
{
	float h = (p.z - base) / thick;
	if (h <= 0 || h >= 1) return 0;
	float cov = cwe_coverage(p.xy, s, base + 0.3 * thick);
	if (cov <= 0.001) return 0;
	// v6: fair-weather cumulus are wider than tall. A cloud's top rises with its cover (thin cover = flat little clouds,
	// dense = towers), the base is soft over its lowest tenth, the dome rounds off over the top 60 % (v5 filled the whole
	// 1.5 km slab wherever there was cover: tall thin columns, run 20261107_123406).
	// v7: fair-weather cumulus are 1-2 km wide and 0.3-0.6 km tall (v6's 0.7 km footprints reaching 0.9 km read as towers).
	float top = 0.12 + 0.55 * cov * sqrt(cov);
	if (h >= top) return 0;
	// The cover narrows with height (a dome over a wide base), so no cloud is a vertical prism of its footprint.
	// (h^2 narrowing within the cloud's own height: a round dome. v6's linear narrowing drew cones, flame-like tops.)
	float hh = saturate(h / top);
	cov = saturate((cov - hh * hh * 0.7) / (1.0 - hh * hh * 0.7));
	if (cov <= 0.001) return 0;
	float grad = saturate(h / 0.1) * saturate((top - h) / (top * 0.6));
	float4 n = cwe_noise_vol(float3((p.xy + drift.xy) / 1600.0, (p.z + drift.z) / 1600.0));
	float shape = saturate((n.r * grad - (1.0 - cov)) / max(cov, 0.05));
	if (shape <= 0.001) return 0;
	if (detail)
	{
		float dn = cwe_noise_vol(float3((p.xy + drift.xy * 1.15) / 380.0, (p.z + drift.z * 2.0) / 380.0)).g;
		float erode = lerp(dn, 1.0 - dn, saturate(h * 3.0)) * 0.42;   // wispy at the base, billowy higher up
		shape = saturate((shape - erode) / (1.0 - erode));
		shape = smoothstep(0.02, 0.45, shape);   // v8: crisper edges (native's photo cumulus are sharp-edged)
	}
	return shape;
}

float cwe_hg(float mu, float g)
{
	float g2 = g * g;
	return (1 - g2) / (4 * CWE_PI * pow(max(1 + g2 - 2 * g * mu, 1e-4), 1.5));
}

// ---- v10: the night of our own (sky_own_night; texel (4, 0).a) ----
// The celestial frame (fixed to the stars: x the vernal point, z the north celestial pole) of a direction d (east, north,
// up) seen from latitude lat, the sky turned by the local sidereal angle lst (radians): WorldClock.Direction's inverse.
float3 cwe_celestial(float3 d, float lat, float lst)
{
	float sp = sin(lat), cp = cos(lat);
	float qc = cp * d.z - sp * d.y;   // cos(dec) cos(H)
	float qs = -d.x;                  // cos(dec) sin(H)
	float qz = sp * d.z + cp * d.y;   // sin(dec)
	float sl = sin(lst), cl = cos(lst);
	return float3(cl * qc + sl * qs, sl * qc - cl * qs, qz);
}

// A body at declination dec and hour angle ha from latitude lat: (east, north, up), exactly as WorldClock.Direction.
float3 cwe_direction(float lat, float dec, float ha)
{
	float sp = sin(lat), cp = cos(lat), sd = sin(dec), cd = cos(dec), ch = cos(ha);
	return float3(-cd * sin(ha), cp * sd - sp * cd * ch, sp * sd + cp * cd * ch);
}

// An integer hash (the frac hashes above lose their bits on the star grid's large cell numbers).
uint cwe_uhash(uint x)
{
	x ^= x >> 16; x *= 0x7feb352du; x ^= x >> 15; x *= 0x846ca68bu; x ^= x >> 16;
	return x;
}

float cwe_u01(uint x, uint k)
{
	return (cwe_uhash(x ^ (k * 0x9e3779b9u)) & 0x00ffffffu) / 16777216.0;
}

// One layer of stars on the celestial direction r: at most one star a cell of an n x n grid on each cube face (probability
// p at a face's centre, less toward its corners by the cell's solid angle, so the sky is evenly sown), kept a quarter cell
// off the borders so one cell's lookup sees it whole. A Gaussian `sigma` radians wide; brightness b_lo..b_hi with most stars
// faint (b^5); a white-to-blue or white-to-amber tint; twinkle (scintillation) scaled by tw (stronger low down).
float3 cwe_star_layer(float3 r, float n, float p, float sigma, float b_lo, float b_hi, uint salt, float tw)
{
	float3 a = abs(r);
	float2 uv;
	uint face;
	if (a.x >= a.y && a.x >= a.z) { uv = r.yz / a.x; face = r.x > 0 ? 0u : 1u; }
	else if (a.y >= a.z) { uv = r.xz / a.y; face = r.y > 0 ? 2u : 3u; }
	else { uv = r.xy / a.z; face = r.z > 0 ? 4u : 5u; }
	float2 cell = min(floor((uv * 0.5 + 0.5) * n), n - 1.0);
	uint seed = ((face * (uint)n + (uint)cell.y) * (uint)n + (uint)cell.x) * 7u + salt;
	float2 cuv = (cell + 0.5) / n * 2.0 - 1.0;
	if (cwe_u01(seed, 0u) > p * pow(1.0 + dot(cuv, cuv), -1.5)) return 0;
	float2 suv = (cell + 0.25 + 0.5 * float2(cwe_u01(seed, 1u), cwe_u01(seed, 2u))) / n * 2.0 - 1.0;
	float3 sd;
	if (face == 0u) sd = float3(1, suv.x, suv.y);
	else if (face == 1u) sd = float3(-1, suv.x, suv.y);
	else if (face == 2u) sd = float3(suv.x, 1, suv.y);
	else if (face == 3u) sd = float3(suv.x, -1, suv.y);
	else if (face == 4u) sd = float3(suv.x, suv.y, 1);
	else sd = float3(suv.x, suv.y, -1);
	float dist = length(r - normalize(sd));
	float b = lerp(b_lo, b_hi, pow(cwe_u01(seed, 3u), 5.0));
	float t = cwe_u01(seed, 4u);
	float3 tint = t < 0.5 ? lerp(float3(0.78, 0.86, 1.0), float3(1, 1, 1), t * 2.0) : lerp(float3(1, 1, 1), float3(1.0, 0.82, 0.6), (t - 0.5) * 2.0);
	float twinkle = 1.0 + tw * sin(g_time_var * (5.0 + 9.0 * cwe_u01(seed, 5u)) + 6.2832 * cwe_u01(seed, 6u));
	return tint * (b * max(twinkle, 0.0) * exp(-(dist * dist) / (sigma * sigma)));
}

// 16-bit values packed in two bytes of the parameter texture (hi, lo), 0..1.
float cwe_u16(float hi, float lo)
{
	return (round(hi * 255.0) * 256.0 + round(lo * 255.0)) / 65535.0;
}

PS_OUTPUT main_ps(VS_OUTPUT_SKYBOX In)
{
	PS_OUTPUT Output;
	Output.RGBColor.a = 1;

	float3 view_dir_unorm = (g_camera_position.xyz - In.fog_position.xyz);
	float scatter_dist = length(view_dir_unorm);
	float3 real_view_dir = normalize(g_camera_position.xyz - In.render_position.xyz);
	float4 prm = diffuse2_texture.Load(int3(0, 0, 0));
	uint flags = (uint)round(prm.a * 255.0);   // v11: 1 true direction, 2 the clouds' jitter turns each frame, 4 native's moon picture
	// The look direction, world, z up. v11 (flag 1): from the render position -- what the screen shows, and what native's sun
	// and moon disc are placed by. The fog position (v4-v10) carries the skybox entity's scale: its elevations came out steeper
	// than the screen's (our moon 3-4.5 degrees under the engine's, run s_night1).
	float3 d = (flags & 1u) ? -real_view_dir : -view_dir_unorm / scatter_dist;
	float3 s = normalize(-g_sun_direction.xyz);                           // toward the sun (or the moon at night)
	float pix = max(length(ddx(d)), length(ddy(d)));                       // a pixel's angular size (v10: the stars' width)

	float sky_gain = prm.r * 16.0;
	float cloud_gain = prm.g * 16.0;
	float cloud_height = max(prm.b * 8000.0, 300.0);
	float sun_power = length(g_sun_color.rgb) * 0.57735;
	// v9: the real sun for the sky's colour (texel (1, 0): direction x 0.5 + 0.5, a = 1 when set). After sunset the engine's
	// light is the moon (the director), so scattering from it drew a brown-grey dusk; twilight needs the sun below the
	// horizon, at a fixed reference power (the photo presets' noon sun, 1000). The clouds stay lit by the engine's own light
	// (sun by day, moon by night), which also casts their shadows.
	float4 prm1 = diffuse2_texture.Load(int3(1, 0, 0));
	bool true_sun = prm1.a > 0.5;
	float3 ss = true_sun ? normalize(prm1.xyz * 2.0 - 1.0) : s;
	float sky_power = true_sun ? 1000.0 : sun_power;
	// v17 (sky_own_dusk_match): the sky's own strength dimmed as the preset opens the exposure, so the sky and the zenith and horizon
	// glow on the clouds dim together (v16 dimmed the sky alone: white clouds at 18:00). 0 (an older DLL's texture) = full.
	float4 prm6d = diffuse2_texture.Load(int3(6, 0, 0));
	if (prm6d.b > 0.0) sky_power *= prm6d.b;
	float day = true_sun ? smoothstep(-0.16, -0.03, ss.z) : saturate(sun_power / 60.0);   // night below ~ -9 deg
	float night_w = 1.0 - day;

	float3 dd = d;
	dd.z = max(dd.z, -0.02);                                               // under the horizon: the horizon's own colour
	dd = normalize(dd);
	float3 sun_t;
	float3 sky = 0;
	if (ss.z > -0.32 || !true_sun) sky = cwe_scatter(dd, ss, sun_t) * sky_power * sky_gain;   // (v10: none once the sun is past -18.7 deg)

	// v10: our own night (texels 2-4, OwnSky.ParamTexture): the stars turned by the local sidereal angle (mesh vector
	// argument 2 .x, degrees, written every frame by OwnSky.Stars), the moon at its right ascension and declination (16-bit)
	// lit by the real sun, so its phase and the tilt of its terminator are the sky's own; its light scattered in the air; and a
	// base glow at native's own night level (its night texture's mean, times the engine's sky brightness), so the night is as
	// bright as native's and follows the director's exposure, moonlit nights included.
	float4 prm2 = diffuse2_texture.Load(int3(2, 0, 0));
	float4 prm3 = diffuse2_texture.Load(int3(3, 0, 0));
	float4 prm4 = diffuse2_texture.Load(int3(4, 0, 0));
	float4 prm5 = diffuse2_texture.Load(int3(5, 0, 0));   // v11: the moon's fill of its texture / 2, the stars' width / 4
	bool own_night = prm4.a > 0.5;
	float3 nat = 0, moon = float3(0, 0, -1);
	float nat_lum = 0, moon_lit = 0, lat = 0, lst = 0;
	if (own_night)
	{
		uint tw_, th_, tm_;
		diffuse_texture.GetDimensions(0, tw_, th_, tm_);
		nat = diffuse_texture.SampleLevel(linear_clamp_sampler, float2(0.5, 0.5), max((float)tm_ - 1.0, 0.0)).rgb * g_sky_brightness;
		nat_lum = max(dot(nat, float3(0.2126, 0.7152, 0.0722)), 1e-5);
		lat = (prm3.r * 2.0 - 1.0) * 0.5 * CWE_PI;
		lst = g_mesh_vector_argument_2.x * (CWE_PI / 180.0);
		float ra_m = cwe_u16(prm2.r, prm2.g) * 2.0 * CWE_PI;
		float dec_m = (cwe_u16(prm2.b, prm2.a) * 2.0 - 1.0) * 0.5 * CWE_PI;
		moon = cwe_direction(lat, dec_m, lst - ra_m);
		moon_lit = saturate((1.0 - dot(moon, ss)) * 0.5);   // the lit share of the disc (full when opposite the sun)
	}
	float3 sun_t_eng;
	cwe_scatter(float3(0, 0, 1), s, sun_t_eng);   // the engine light's own transmittance (moonlight by night)

	// The clouds (v4): a slab cloud_height above the eye, 1.5 km thick, ray-marched (28 steps, 4 toward the sun at each),
	// lit by the sun through the cloud between (Beer, powder, two-lobe phase) and by the sky above (the zenith's scattered
	// light), fading into the haze far off.
	float trans = 1;
	float3 clouds = 0;
	if (d.z > 0.02 && cloud_gain > 0)
	{
		float base = cloud_height, thick = 900.0;
		float t0 = base / d.z;
		if (t0 < 45000.0)
		{
			float t1 = min((base + thick) / d.z, t0 + 4500.0);
			const int N = 24;
			float dt = (t1 - t0) / N;
			// Blue noise (the engine's own bluenoise texture, slot 8, as native's sky uses it): v5's interleaved gradient
			// noise drew a regular diagonal stripe with no TAA to hide it.
			float jitter = sample_texture(texture8, point_sampler, In.Pos.xy / 1024.0).x;
			// v11 (flag 2): the pattern shifted by a per-frame hash (the time's bits change every frame), so TAA (the user's
			// antialiasing) averages it away; fixed, it drew grain along moonlit cloud edges (run s_night1).
			if (flags & 2u) jitter = frac(jitter + cwe_uhash(asuint(g_time_var)) * (1.0 / 4294967296.0));
			float2 dir = normalize(-g_global_wind_direction.xy + 1e-6);
			float3 drift = float3(dir * cloud_shadow_speed * 11.67 * g_time_var, g_time_var * 2.0);   // z: slow forming and thinning
			float mu = dot(d, s);
			float phase = 0.35 + 5.0 * cwe_hg(mu, 0.55) + 0.6 * cwe_hg(mu, -0.25);
			// v8: the sun as the clouds see it, from their own height (at sunset far less reddened and dimmed than at the
			// ground: gold and pink, where the ground-level colour drew muddy brown undersides).
			float3 pc = float3(0, 0, CWE_R_EARTH + max(g_camera_position.z, 0) + base + 0.4 * thick);
			float2 odc = cwe_light_depth(pc, s);
			float3 sun_cloud = exp(-((CWE_BETA_R + CWE_BETA_O) * odc.x + CWE_BETA_M * 1.1 * odc.y));
			float3 sunC = sun_cloud * sun_power * cloud_gain * 0.12;
			// v10, our own night: the engine's light is then the moon (the director: up to MoonIntensity 2.5 at a high full
			// moon), far brighter than native's night sky the night exposure is set for. The clouds take it at the night's own
			// level instead (its share of a high full moon x native's night radiance x 6) and the night sky's glow as their
			// ambient, so they read as moonlit clouds against the stars, not daylit ones.
			float3 ambN = 0;
			if (own_night)
			{
				sunC = lerp(sunC, sun_cloud * saturate(sun_power / 2.5) * nat_lum * 6.0 * cloud_gain, night_w);
				ambN = nat * 0.8 * night_w;
			}
			float3 tz;
			float3 zen = cwe_scatter(float3(0, 0, 1), ss, tz) * sky_power * cloud_gain * 2.2;
			// The low sky toward the sun lights the undersides (the warm bounce of a sunset deck).
			float3 glow = cwe_scatter(normalize(float3(ss.xy + 1e-4, 0.08)), ss, tz) * sky_power * cloud_gain * 1.4;
			[loop]
			for (int i = 0; i < N; i++)
			{
				float tt = t0 + (i + jitter) * dt;
				float3 p = float3(g_camera_position.xy + d.xy * tt, d.z * tt);
				float dens = cwe_cloud_volume(p, s, base, thick, drift, true);
				if (dens > 0.002)
				{
					float od = 0, prev = 0;
					[unroll]
					for (int k = 1; k <= 3; k++)
					{
						float dist = k * k * 80.0;
						od += cwe_cloud_volume(p + s * dist, s, base, thick, drift, false) * (dist - prev);
						prev = dist;
					}
					float ts = exp(-0.02 * od);   // v8: stronger self-shadowing (darker sides and bases)
					float powder = 1.0 - exp(-2.5 * dens);
					float hfrac = saturate((p.z - base) / thick);
					float3 light = sunC * ts * phase * (0.35 + 0.65 * powder) + zen * (0.25 + 0.75 * hfrac) + glow * (1.0 - hfrac) * 0.35 + ambN * (0.6 + 0.4 * hfrac);
					float a = (1.0 - exp(-0.016 * dens * dt)) * exp(-tt / 32000.0);
					clouds += trans * a * light;
					trans *= 1.0 - a;
					if (trans < 0.02) break;
				}
			}
		}
	}
	// v10, our own night, behind the clouds (x trans): the base glow, the moonlit air, the Milky Way, the stars, the moon.
	float3 behind = 0;
	// v12 (flag 8, sky_own_points_after_fog): the stars, the Milky Way and the moon go on AFTER native's fog
	// (apply_advanced_fog_sky), in units of the fogged sky behind them. The fog returns lerp(fog colour, ours, fogInt) with the
	// fog's luminance set to the engine's sky brightness: at 02:00 it covered the whole night sky -- ours and native's frames
	// matched to 0.4 levels, and star gain 16 or a darker base changed nothing (run s_night2). ptsN: night, in units of the
	// reference (the fogged sky's luminance; v11: native's night radiance, before the fog); ptsD: the moon by day, absolute.
	float3 ptsN = 0, ptsD = 0;
	if (own_night)
	{
		float3 r = cwe_celestial(d, lat, lst);
		float up = saturate(d.z / 0.004 + 0.5);                            // none of the sky's own below the horizon
		float air = 1.0 / max(d.z + 0.025, 0.025);                         // the air mass, roughly
		float ext = exp(-0.12 * (min(air, 40.0) - 1.0));                   // dimmer low down
		// The base glow: native's night radiance, a little brighter toward the horizon.
		behind += nat * lerp(1.3, 0.8, sqrt(saturate(dd.z))) * night_w * (prm4.r * 8.0);
		// The moonlit air: single scattering at the moon, a high full moon's zenith about the base glow x gain.
		if (moon.z > -0.12 && night_w > 0.01)
		{
			float3 tmo_;
			behind += cwe_scatter(dd, moon, tmo_) * (nat_lum / 0.02) * moon_lit * night_w * (prm4.b * 8.0);
		}
		// The stars and the Milky Way as the sky darkens: dimmer and twinkling more low down, faint ones first lost.
		float star_w = night_w * night_w * up * ext;
		// v12 (flag 8): against the fogged sky's own luminance a star keeps its contrast however bright the sky behind it, so
		// they come out with the sun's depth instead (none at -8 degrees, all by -16: nautical twilight into night), and a high
		// bright moon washes them (as the Milky Way).
		if (flags & 8u) star_w = (1.0 - smoothstep(-0.28, -0.14, ss.z)) * up * ext * (1.0 - 0.6 * moon_lit * saturate(moon.z * 4.0));
		if (star_w > 0.001)
		{
			float tw = 0.15 + 0.35 * saturate((air - 1.0) / 6.0);
			// v11: every layer at least the texel-5 width (sky_own_star_size, default 1.2 px): v10's 0.6-1.0 px stars slipped off
			// their pixel in some of TAA's jittered frames and its history clamp dimmed them (~17 stars a frame in s_night1).
			float sw = pix * max(prm5.g * 4.0, 0.3);
			float3 st = cwe_star_layer(r, 384.0, 0.02, sw, 0.06, 0.6, 11u, tw)
			          + cwe_star_layer(r, 96.0, 0.05, sw * 1.1, 0.3, 2.5, 23u, tw)
			          + cwe_star_layer(r, 24.0, 0.12, sw * 1.25, 1.5, 8.0, 37u, tw);
			ptsN += st * (prm3.g * 32.0) * star_w;
			// The Milky Way: a band about the galactic equator (Earth's galactic pole and centre), mottled, split by dark lanes,
			// washed out by a bright moon.
			float3 gp = float3(-0.868, -0.198, 0.456), gc = float3(-0.061, -0.873, -0.485);
			float gz = dot(r, gp);
			float band = exp(-(gz * gz) / 0.04);
			if (band > 0.01)
			{
				float mott = 0.35 + 0.65 * cwe_fbm3(r * 7.0 + 3.0);
				float lane = 1.0 - 0.65 * smoothstep(0.5, 0.75, cwe_noise3(r * 11.0 + 9.0)) * exp(-(gz * gz) / 0.0049);
				float core = 0.6 + 0.9 * pow(saturate(dot(r, gc)), 2.0);
				float wash = 1.0 - 0.8 * moon_lit * saturate(moon.z * 4.0);
				ptsN += float3(1.0, 0.95, 0.88) * (band * mott * lane * core * wash * prm4.g * 8.0) * star_w;
			}
		}
		// The moon: a sphere lit by the real sun (its phase and terminator are the sky's own), mottled maria, darker at the
		// limb, a little earthshine on the dark side, a halo in the air. At night gain x the base glow; by day a pale disc
		// half again as bright as the sky behind it.
		float mrad = max(prm3.a * 2.0, 0.05) * (CWE_PI / 180.0);
		float cm = dot(d, moon);
		if ((flags & 4u) && cm > 0.0 && moon.z > -0.05)
		{
			// v11 (flag 4): native's own moon picture (the skybox's sun-flare texture, which native draws at the engine's light
			// -- the moon at night) mapped exactly as calculate_sun_flare_texture_color maps it, so native's size and look, lit as
			// a sphere by the real sun: its phase and terminator are the sky's own. The disc fills `fill` of the texture's half
			// width (texel 5 .r x 2); its angular radius is then fill / (4 g_sun_size_inv).
			float3 gsd = -moon;
			float3 mside = normalize(cross(gsd, float3(0, 0, 1)) + float3(1e-5, 0, 0));
			float3 mup = normalize(cross(mside, gsd));
			float fill = max(prm5.r * 2.0, 0.2);
			// v13 (flag 16): our own size -- the angular radius in texel 5 .b x 4 degrees -- not native's g_sun_size_inv, which native
			// sets per hour (02:30 in s_night3: native drew no moon and ours was a halo without a disc).
			float gsi = (flags & 16u) ? fill / max(4.0 * prm5.b * 4.0 * (CWE_PI / 180.0), 1e-4) : g_sun_size_inv;
			float2 mtx = 2.0 * gsi * float2(dot(d - moon, mside), dot(d - moon, mup)) + 0.5;
			float mr = fill / max(4.0 * gsi, 1e-3);
			float levelN = prm3.b * 64.0 * (1.0 - day), levelD = 0.5 * dot(sky, float3(0.2126, 0.7152, 0.0722)) * day;
			if (all(mtx > 0.0) && all(mtx < 1.0))
			{
				float4 mt = sample_specular_texture_level(float4(mtx, 0.0, 0.0));
				INPUT_TEX_GAMMA(mt.rgb);
				float2 q = (mtx - 0.5) * 2.0 / fill;
				float zz = sqrt(saturate(1.0 - dot(q, q)));
				float3 nrm = q.x * mside + q.y * mup - zz * moon;
				float lit = smoothstep(-0.04, 0.08, dot(nrm, ss));
				float3 m_ = mt.rgb * ((lit + 0.012) * up);
				ptsN += m_ * levelN;
				ptsD += m_ * levelD;
			}
			float halo = exp(-(1.0 - cm) / max(0.00025, 1.6 * mr * mr)) * 0.15 + exp(-(1.0 - cm) / max(0.004, 10.0 * mr * mr)) * 0.02;
			float3 h_ = float3(0.9, 0.93, 1.0) * (halo * moon_lit * night_w * up);
			ptsN += h_ * levelN;
			ptsD += h_ * levelD;
		}
		else if (!(flags & 4u) && cm > cos(mrad * 30.0) && moon.z > -0.05)
		{
			float3 mu_ = normalize(cross(moon, float3(0, 0, 1)) + float3(1e-5, 0, 0));
			float3 mv_ = cross(mu_, moon);
			float2 q = float2(dot(d - moon, mu_), dot(d - moon, mv_)) / mrad;
			float q2 = dot(q, q);
			float levelN = prm3.b * 64.0 * (1.0 - day), levelD = 0.5 * dot(sky, float3(0.2126, 0.7152, 0.0722)) * day;
			if (q2 < 1.0 + 4.0 * pix / mrad)
			{
				float zz = sqrt(saturate(1.0 - q2));
				float3 nrm = q.x * mu_ + q.y * mv_ - zz * moon;
				float lit = smoothstep(-0.04, 0.08, dot(nrm, ss));
				float maria = cwe_fbm(q * 2.2 + 7.1);
				float albedo = 1.0 - 0.38 * smoothstep(0.42, 0.68, maria);
				float limb = 0.82 + 0.18 * zz;
				float edge = saturate((1.0 - sqrt(q2)) * mrad / max(pix, 1e-6) + 0.5);
				float3 m_ = float3(1.0, 0.97, 0.92) * (albedo * limb * (lit + 0.012) * edge * up);
				ptsN += m_ * levelN;
				ptsD += m_ * levelD;
			}
			float halo = exp(-(1.0 - cm) / 0.00025) * 0.15 + exp(-(1.0 - cm) / 0.004) * 0.02;
			float3 h_ = float3(0.9, 0.93, 1.0) * (halo * moon_lit * night_w * up);
			ptsN += h_ * levelN;
			ptsD += h_ * levelD;
		}
	}
	sky = sky * trans + clouds + behind * trans;
	if (!(flags & 8u)) sky += (ptsN * nat_lum + ptsD) * trans;   // (v11: before the fog, in units of native's night radiance)
	float cover = 1.0 - trans;

	// Native's sun disc, hidden behind cloud. v11: with our own night, not while the engine's light is the moon (the director
	// lights by the moon once the sun is 6 degrees down): ours is drawn above with its phase, and native's flare drew a second,
	// phaseless one beside it (run s_night1).
	float flare_w = 1.0 - cover;
	if (own_night && true_sun && dot(s, ss) < 0.998) flare_w = 0.0;
	sky += calculate_sun_flare_texture_color(In) * flare_w;

	// Night, when ours is off: native's own sky texture (stars) as the light goes (the moon's light is tiny next to the sun's).
	if (!own_night && day < 1)
	{
		float2 uv;
		float3 v = float3(d.x, d.y, d.z);
		uv.x = (atan2(v.y, v.x) + RGL_PI) / (2.0 * RGL_PI);
		uv.y = saturate(acos(saturate(v.z)) / RGL_PI * 2.0);
		float3 night = sample_diffuse_texture_level(linear_clamp_sampler, float4(uv, 0, 0)).rgb * g_sky_brightness;
		sky = lerp(night, sky, day);
	}

	apply_advanced_fog_sky(sky, real_view_dir, view_dir_unorm.z, scatter_dist, g_mesh_vector_argument_2.w < 1.0);
	// v12 (flag 8): the stars, the Milky Way and the moon on the fogged sky, in units of its luminance here, under our clouds.
	if (flags & 8u)
	{
		float bg = max(dot(sky, float3(0.2126, 0.7152, 0.0722)), 1e-6);
		sky += (ptsN * bg + ptsD) * trans;
	}
	Output.RGBColor.rgb = output_color(sky);
	return Output;
}

#endif
