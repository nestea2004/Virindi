// Dereth's ground: each triangle knows the terrain type at its three corners (CUSTOM0) and
// blends those three textures by barycentric weight (COLOR), sharpened so the ground reads
// as patches of grass, dirt and rock rather than a smear.
shader_type spatial;
render_mode cull_disabled, diffuse_lambert, specular_disabled;

uniform sampler2DArray layers : source_color, filter_linear_mipmap_anisotropic, repeat_enable;
uniform float sharpness = 3.0;

varying flat vec3 types;
varying vec3 weights;

void vertex() {
	types = CUSTOM0.xyz;
	weights = COLOR.rgb;
}

void fragment() {
	// On a triangle's edge (and with MSAA, just past it) a weight can come out a hair below
	// zero, and pow() of a negative number is undefined: black pixels along every edge.
	vec3 w = pow(clamp(weights, 0.0, 1.0), vec3(sharpness));
	w /= max(w.x + w.y + w.z, 1e-6);
	vec3 a = texture(layers, vec3(UV, types.x)).rgb;
	vec3 b = texture(layers, vec3(UV, types.y)).rgb;
	vec3 c = texture(layers, vec3(UV, types.z)).rgb;
	ALBEDO = a * w.x + b * w.y + c * w.z;
	ROUGHNESS = 1.0;
}
