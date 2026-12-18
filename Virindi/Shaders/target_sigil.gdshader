// The target sigil: a ground ring drawn on a flat quad, procedurally, so it costs one draw call.
// From the rim inward: three chevrons pointing at the target, a broken outer ring of six
// arcs turning one way, a band of fine ticks turning the other, and a thin inner ring with one
// gap, over a faint glow. Additive, so it reads as light cast on the ground.
shader_type spatial;
render_mode unshaded, blend_add, depth_draw_never, cull_disabled, shadows_disabled;

uniform vec4 colour : source_color = vec4(1.0, 0.35, 0.2, 1.0);
uniform float intensity = 1.0;   // eased up from 0 when a target is locked
uniform float spin = 0.6;        // radians per second of the outer ring


float ring(float d, float r, float w) { return smoothstep(w, 0.0, abs(d - r)); }

void fragment() {
    vec2 p = UV * 2.0 - 1.0;
    float d = length(p);
    float a = atan(p.y, p.x);
    float t = TIME;

    // Outer ring: six arcs with gaps, turning.
    float ao = fract((a + t * spin) / TAU * 6.0);
    float outer = ring(d, 0.86, 0.035) * step(0.16, ao) * step(ao, 0.84);

    // Tick band between the rings, turning the other way.
    float at = fract((a - t * spin * 0.4) / TAU * 48.0);
    float ticks = smoothstep(0.69, 0.71, d) * smoothstep(0.79, 0.77, d) * step(at, 0.22);

    // Inner ring with a single gap, turning faster.
    float ai = fract((a - t * spin * 1.8) / TAU);
    float inner = ring(d, 0.62, 0.02) * step(0.1, ai);

    // Three chevrons at the rim pointing inward, breathing in and out.
    float chevrons = 0.0;
    for (int i = 0; i < 3; i++) {
        float ang = float(i) * TAU / 3.0 + t * spin;
        vec2 dir = vec2(cos(ang), sin(ang));
        vec2 q = vec2(dot(p, dir), dot(p, vec2(-dir.y, dir.x)));
        float tip = 0.82 - 0.035 * sin(t * 4.0);
        chevrons += step(abs(q.y), (q.x - tip) * 0.55) * step(q.x, tip + 0.16);
    }

    float glow = exp(-d * d * 5.0) * 0.12 + smoothstep(1.0, 0.5, d) * 0.05;
    float v = (outer + ticks * 0.7 + inner * 0.9 + chevrons + glow) * step(d, 1.0);
    float shimmer = 0.85 + 0.15 * sin(t * 7.0 + d * 22.0);

    ALBEDO = colour.rgb * shimmer * intensity;
    ALPHA = clamp(v, 0.0, 1.0) * colour.a * intensity;
}
