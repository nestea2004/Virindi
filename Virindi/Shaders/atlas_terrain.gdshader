// The map's ground: one flat 16x16 patch drawn many times (see TerrainQuadtree). The height grid of
// the whole world is a texture; each vertex reads its height there, and slides onto the next coarser
// level's grid as it nears that level's distance (CDLOD), so levels meet without cracks or pops.
shader_type spatial;
render_mode cull_disabled, diffuse_lambert, specular_disabled;

uniform sampler2D heights : filter_nearest, repeat_disable;
uniform sampler2D kinds : filter_nearest, repeat_disable; // r: ground texture layer / 255, g: water
uniform sampler2D colours : source_color, filter_linear_mipmap_anisotropic, repeat_disable;
uniform sampler2DArray layers : source_color, filter_linear_mipmap_anisotropic, repeat_enable;
uniform float cells = 2040.0;
uniform float cell_size = 24.0;
uniform vec3 eye;             // where the detail is measured from (the shadow pass has another camera)
uniform float nearest = 2600.0; // level 0's reach, metres
uniform float top_level = 6.0;
uniform float half_world = 24480.0;
uniform float relief = 1.0;
uniform bool grid = false;
uniform bool contours = false;

varying vec2 at; // in cells, x east, y north

float raw(ivec2 p) { return texelFetch(heights, clamp(p, ivec2(0), ivec2(int(cells))), 0).r; }

float height(vec2 p) {
	p = clamp(p, vec2(0.0), vec2(cells));
	ivec2 i = ivec2(floor(p));
	vec2 f = p - vec2(i);
	return mix(mix(raw(i), raw(i + ivec2(1, 0)), f.x), mix(raw(i + ivec2(0, 1)), raw(i + ivec2(1, 1)), f.x), f.y);
}

vec3 place(vec2 p) { return vec3(p.x * cell_size - half_world, height(p), half_world - p.y * cell_size); }

void vertex() {
	vec2 quad = VERTEX.xz;
	float level = INSTANCE_CUSTOM.z, step_size = exp2(level);
	vec2 p = INSTANCE_CUSTOM.xy + quad * step_size;
	if (level < top_level) {
		float reach = nearest * step_size;
		float k = clamp((distance(place(p), eye) / reach - 0.75) / 0.2, 0.0, 1.0);
		p -= mod(quad, 2.0) * step_size * k;
	}
	p = clamp(p, vec2(0.0), vec2(cells));
	at = p;
	VERTEX = place(p);
	NORMAL = vec3(0.0, 1.0, 0.0);
}

vec3 ground(ivec2 p, vec2 uv, vec2 dx, vec2 dy) {
	float layer = floor(texelFetch(kinds, clamp(p, ivec2(0), ivec2(int(cells))), 0).r * 255.0 + 0.5);
	return textureGrad(layers, vec3(uv, layer), dx, dy).rgb;
}

float line(float v, float width) {
	float d = abs(fract(v - 0.5) - 0.5) / max(fwidth(v), 1e-5);
	return 1.0 - clamp(d - width, 0.0, 1.0);
}

void fragment() {
	vec2 dx = dFdx(at), dy = dFdy(at);
	float pixel = max(length(dx), length(dy)); // cells per pixel
	// Slopes over a pixel or a cell, whichever is bigger; far off they are drawn up so hills read.
	float s = max(1.0, pixel);
	vec2 slope = vec2(height(at + vec2(s, 0.0)) - height(at - vec2(s, 0.0)), height(at + vec2(0.0, s)) - height(at - vec2(0.0, s))) / (2.0 * s * cell_size);
	slope *= mix(1.0, 2.2, smoothstep(0.1, 1.5, pixel)) * relief;
	NORMAL = normalize((VIEW_MATRIX * vec4(normalize(vec3(-slope.x, 1.0, slope.y)), 0.0)).xyz);

	vec3 far = texture(colours, (at + 0.5) / (cells + 1.0)).rgb;
	float detail = 1.0 - smoothstep(0.12, 0.45, pixel);
	vec3 c = far;
	if (detail > 0.0) {
		// The four corners' own textures, blended as the game's ground is: patches, not a smear.
		// The corners' reach wanders a little, or every patch would be a square.
		vec2 stray = at + 0.22 * vec2(sin(at.y * 5.1 + sin(at.x * 3.7) * 1.3), sin(at.x * 4.7 + sin(at.y * 4.3) * 1.3))
			+ 0.07 * vec2(sin(at.y * 17.0 + at.x * 6.0), sin(at.x * 19.0 - at.y * 5.0));
		ivec2 i = ivec2(floor(stray));
		vec2 f = stray - vec2(i);
		vec4 w = pow(vec4((1.0 - f.x) * (1.0 - f.y), f.x * (1.0 - f.y), (1.0 - f.x) * f.y, f.x * f.y), vec4(1.7));
		w /= w.x + w.y + w.z + w.w;
		vec2 uv = vec2(at.x, -at.y), ux = vec2(dx.x, -dx.y), uy = vec2(dy.x, -dy.y);
		vec3 near = ground(i, uv, ux, uy) * w.x + ground(i + ivec2(1, 0), uv, ux, uy) * w.y
			+ ground(i + ivec2(0, 1), uv, ux, uy) * w.z + ground(i + ivec2(1, 1), uv, ux, uy) * w.w;
		c = mix(far, near, detail);
	}
	if (contours) {
		float h = height(at) / 10.0;
		c = mix(c, vec3(0.05, 0.03, 0.01), 0.45 * line(h, 0.2) * (1.0 - smoothstep(0.25, 0.6, fwidth(h))));
	}
	if (grid) c = mix(c, vec3(1.0, 0.86, 0.5), 0.32 * max(line(at.x / 8.0, 0.0), line(at.y / 8.0, 0.0)) * (1.0 - smoothstep(0.04, 0.12, pixel / 8.0)));
	ALBEDO = c;
	ROUGHNESS = 1.0;
}
