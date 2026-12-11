shader_type sky;

uniform float brightness : hint_range(0.0, 1.0) = 1.0;

float star_hash(vec2 cell) {
	vec3 p = fract(vec3(cell.xyx) * 0.1031);
	p += dot(p, p.yzx + 33.33);
	return fract((p.x + p.y) * p.z);
}

void sky() {
	vec3 ray = EYEDIR;
	float height = ray.y;
	float horizon = exp(-abs(height + 0.035) * 8.0);
	float blue_light = max(dot(ray, normalize(vec3(-0.55, 0.05, -0.8))), 0.0);
	float violet_light = max(dot(ray, normalize(vec3(0.85, 0.26, -0.5))), 0.0);
	vec3 color = vec3(0.006, 0.012, 0.033);
	color += vec3(0.006, 0.046, 0.087) * horizon * pow(blue_light, 4.0);
	color += vec3(0.033, 0.014, 0.067) * pow(violet_light, 5.0) * (0.4 + 0.6 * horizon);
	color += vec3(0.017, 0.057, 0.080) * exp(-abs(height + 0.07) * 45.0);

	vec2 stars = SKY_COORDS * vec2(560.0, 280.0);
	float seed = star_hash(floor(stars));
	vec2 star_offset = fract(stars) - 0.5;
	float star = 1.0 - smoothstep(0.06, 0.29, length(star_offset));
	color += vec3(0.44, 0.61, 0.88) * star * smoothstep(0.976, 1.0, seed) * smoothstep(-0.06, 0.20, height);

	if (height < -0.02) {
		vec2 floor_uv = ray.xz * (-1.4 / height);
		vec2 cell = abs(fract(floor_uv * 0.8 - 0.5) - 0.5);
		vec2 major_cell = abs(fract(floor_uv * 0.2 - 0.5) - 0.5);
		float minor = 1.0 - smoothstep(0.007, 0.042, min(cell.x, cell.y));
		float major = 1.0 - smoothstep(0.005, 0.025, min(major_cell.x, major_cell.y));
		float fade = smoothstep(0.035, 0.28, -height) * (1.0 - smoothstep(14.0, 34.0, length(floor_uv)));
		color += (vec3(0.013, 0.059, 0.102) * minor + vec3(0.024, 0.094, 0.163) * major) * fade;
	}

	if (ray.z < -0.45) {
		vec2 scope = ray.xy / -ray.z - vec2(0.0, 0.035);
		float radius = length(scope * vec2(0.82, 1.0));
		float side_arcs = smoothstep(0.28, 0.68, abs(scope.x) / max(radius, 0.001));
		float ring = 1.0 - smoothstep(0.001, 0.004, abs(radius - 0.51));
		float outer = 1.0 - smoothstep(0.001, 0.003, abs(radius - 0.61));
		float halo = exp(-abs(radius - 0.51) * 50.0);
		color += vec3(0.018, 0.096, 0.16) * halo * side_arcs;
		color += vec3(0.05, 0.36, 0.53) * (ring + 0.25 * outer) * side_arcs;
	}

	COLOR = color * brightness;
}
