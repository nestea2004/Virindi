// Portal space: a swirling tunnel of violet and blue light rushing toward the viewer, shown while
// the world loads (logging in, taking a portal). Original art. `fade` 0..1 is the overall
// visibility; `flash` adds the white burst of arriving.
shader_type canvas_item;

uniform float fade : hint_range(0.0, 1.0) = 1.0;
uniform float flash : hint_range(0.0, 1.0) = 0.0;
uniform float speed = 1.0;
uniform vec2 aspect = vec2(1.777, 1.0);

float hash(vec2 p) { return fract(sin(dot(p, vec2(127.1, 311.7))) * 43758.5453); }

float noise(vec2 p)
{
	vec2 i = floor(p), f = fract(p);
	vec2 u = f * f * (3.0 - 2.0 * f);
	return mix(mix(hash(i), hash(i + vec2(1, 0)), u.x), mix(hash(i + vec2(0, 1)), hash(i + vec2(1, 1)), u.x), u.y);
}

float fbm(vec2 p)
{
	float v = 0.0, a = 0.5;
	for (int i = 0; i < 4; i++) { v += a * noise(p); p *= 2.03; a *= 0.5; }
	return v;
}

void fragment()
{
	vec2 p = (UV - 0.5) * aspect;
	float r = length(p) + 1e-4;
	float a = atan(p.y, p.x);
	float t = TIME * speed;

	// Tunnel coordinates: depth grows toward the centre and scrolls inward; the walls twist. The
	// angle is used through cos/sin, so there is no seam where it wraps.
	float depth = 0.35 / r + t * 1.4;
	float th = a + depth * 0.75 + t * 0.3;
	vec2 ring = vec2(cos(th), sin(th));

	float clouds = fbm(ring * 1.6 + vec2(depth * 0.9, depth * 1.4));
	float streaks = pow(fbm(ring * 7.0 + vec2(depth * 0.25, -depth * 0.2)), 3.0) * 2.2;
	float bands = 0.5 + 0.5 * sin(depth * 5.0 + clouds * 4.0);

	vec3 deep = vec3(0.10, 0.02, 0.22);
	vec3 violet = vec3(0.55, 0.20, 0.95);
	vec3 blue = vec3(0.25, 0.55, 1.00);
	vec3 col = mix(deep, violet, clouds * bands);
	col = mix(col, blue, smoothstep(0.55, 0.95, clouds) * 0.7);
	col += vec3(0.75, 0.85, 1.0) * streaks;

	// A bright core far down the tunnel, and darker walls near the screen edge.
	col += vec3(0.9, 0.8, 1.0) * smoothstep(0.22, 0.0, r) * 0.9;
	col *= smoothstep(1.25, 0.25, r) * 0.85 + 0.15;

	col = mix(col, vec3(1.0, 0.97, 1.0), flash);
	COLOR = vec4(col, fade);
}
