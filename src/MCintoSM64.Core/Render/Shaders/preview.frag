#version 450
// Same maths as the OpenGL fragment shader: one texel of the atlas, multiplied
// by the face shade. Tile (0,0) is the grid colour and stays opaque.
layout(location = 0) in vec2 vUv;
layout(location = 1) in vec2 vTile;
layout(location = 2) in float vSpan;
layout(location = 3) in float vShade;

layout(set = 0, binding = 0) uniform sampler2D uAtlas;
layout(push_constant) uniform Push { float uAlpha; } pc;

layout(location = 0) out vec4 oColor;

void main()
{
    vec2 local = fract(vUv);
    vec2 uv = vTile + (local * vSpan);
    vec4 texel = texture(uAtlas, uv);
    vec3 rgb = texel.rgb * vShade;
    float alpha = texel.a * pc.uAlpha;
    if (vTile.x < 0.001 && vTile.y < 0.001) {
        alpha = 1.0;
        rgb = texel.rgb;
    }
    oColor = vec4(rgb, alpha);
}
