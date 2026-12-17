#version 450
// Geometry arrives already projected: the CPU camera (PreviewProjection) turns
// every lattice point into screen space, exactly like the OpenGL and software
// paths. This shader only forwards the data.
layout(location = 0) in vec2 aPos;      // NDC, y already flipped for Vulkan
layout(location = 1) in float aDepth;   // 0 = nearest, 1 = farthest
layout(location = 2) in vec2 aUv;       // texture coordinates in tiles
layout(location = 3) in vec2 aTile;     // atlas origin of the tile
layout(location = 4) in float aSpan;    // atlas size of one tile
layout(location = 5) in float aShade;   // face shade 0..1

layout(location = 0) out vec2 vUv;
layout(location = 1) out vec2 vTile;
layout(location = 2) out float vSpan;
layout(location = 3) out float vShade;

void main()
{
    gl_Position = vec4(aPos, aDepth, 1.0);
    vUv = aUv;
    vTile = aTile;
    vSpan = aSpan;
    vShade = aShade;
}
