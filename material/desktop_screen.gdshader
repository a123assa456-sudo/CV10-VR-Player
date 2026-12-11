shader_type spatial;
render_mode unshaded, cull_disabled;

uniform sampler2D desktop_tex : source_color, filter_linear, repeat_disable;
uniform int stereo_mode = 0;
uniform int cross_eyes = 0;

void fragment() {
	vec2 uv = UV;
	if (stereo_mode == 1) {
		float eye = float(VIEW_INDEX ^ cross_eyes);
		uv.x = (uv.x + eye) * 0.5;
	} else if (stereo_mode == 2) {
		float eye = float(VIEW_INDEX ^ cross_eyes);
		uv.y = (uv.y + eye) * 0.5;
	}
	vec4 tex = texture(desktop_tex, uv);
	ALBEDO = tex.rgb;
}
