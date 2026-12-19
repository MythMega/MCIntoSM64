using Avalonia;
using Avalonia.OpenGL;
using Avalonia.OpenGL.Controls;
using MCintoSM64.Core.App;
using MCintoSM64.Core.Render;

namespace MCintoSM64.App.Rendering;

/// <summary>
/// OpenGL preview: the triangles of <see cref="PreviewGeometry"/> are uploaded
/// as one vertex buffer per layer and drawn from a texture atlas. The geometry
/// is shared with the Vulkan path, so both frame the model identically and the
/// marker overlay stays correct for every backend.
/// </summary>
public sealed class GpuPreviewControl : OpenGlControlBase
{
    // Standard GL constants (Avalonia's GlConsts mirrors them; kept local so a
    // binding change cannot break the build).
    private const int GlDepthTest = 0x0B71;
    private const int GlBlend = 0x0BE2;
    private const int GlSrcAlpha = 0x0302;
    private const int GlOneMinusSrcAlpha = 0x0303;
    private const int GlLess = 0x0201;
    private const int GlArrayBuffer = 0x8892;
    private const int GlDynamicDraw = 0x88E8;
    private const int GlFloat = 0x1406;
    private const int GlTriangles = 0x0004;
    private const int GlTexture2D = 0x0DE1;
    private const int GlRgba = 0x1908;
    private const int GlUnsignedByte = 0x1401;
    private const int GlNearest = 0x2600;
    private const int GlClampToEdge = 0x812F;
    private const int GlTextureMinFilter = 0x2801;
    private const int GlTextureMagFilter = 0x2800;
    private const int GlTextureWrapS = 0x2802;
    private const int GlTextureWrapT = 0x2803;
    private const int GlTexture0 = 0x84C0;
    private const int GlVertexShader = 0x8B31;
    private const int GlFragmentShader = 0x8B30;
    private const int GlColorBufferBit = 0x4000;
    private const int GlDepthBufferBit = 0x0100;

    // vertex layout: ndc(2) depth(1) uv(2) tileOrigin(2) tileSpan(1) shade(1)
    private const int FloatsPerVertex = PreviewGeometry.FloatsPerVertex;

    private int _program;
    private int _vboOpaque;
    private int _vboAlpha;
    private int _vaoOpaque;
    private int _vaoAlpha;
    private int _atlas;
    private int _uniformAlpha = -1;
    private bool _initialised;
    private bool _broken;
    private PreviewScene? _pending;
    private float[] _opaque = Array.Empty<float>();
    private float[] _alpha = Array.Empty<float>();
    private float _alphaFactor = 0.55f;

    public GpuPreviewControl()
    {
        ClipToBounds = true;
    }

    /// <summary>Driver name, for the status line.</summary>
    public string RendererName { get; private set; } = "OpenGL";

    public string? LastError { get; private set; }

    public bool IsBroken => _broken;

    public event EventHandler? FrameDrawn;

    /// <summary>Raised when this control cannot draw, so the editor can fall back.</summary>
    public event EventHandler? FrameFailed;

    public void SetScene(PreviewScene scene)
    {
        _pending = scene;
        RequestNextFrameRendering();
    }

    protected override void OnOpenGlInit(GlInterface gl)
    {
        if (_broken)
        {
            return;
        }

        try
        {
            // A test hook: the auto fallback to Vulkan must be provable on a
            // machine where OpenGL works.
            if (Environment.GetEnvironmentVariable("MCINTOSM64_FORCE_GL_FAIL") == "1")
            {
                throw new InvalidOperationException("OpenGL disabled (MCINTOSM64_FORCE_GL_FAIL=1)");
            }

            _program = BuildProgram(gl);
            _uniformAlpha = gl.GetUniformLocationString(_program, "uAlpha");
            _atlas = gl.GenTexture();
            _vboOpaque = gl.GenBuffer();
            _vboAlpha = gl.GenBuffer();
            _vaoOpaque = gl.GenVertexArray();
            _vaoAlpha = gl.GenVertexArray();
            RendererName = gl.Renderer ?? "OpenGL";
            _initialised = true;
        }
        catch (Exception exception)
        {
            _broken = true;
            LastError = exception.Message;
            Log.Warn("GPU preview init failed: " + exception.Message);
            FrameFailed?.Invoke(this, EventArgs.Empty);
        }
    }

    protected override void OnOpenGlDeinit(GlInterface gl)
    {
        if (!_initialised)
        {
            return;
        }

        try
        {
            gl.DeleteProgram(_program);
            gl.DeleteBuffer(_vboOpaque);
            gl.DeleteBuffer(_vboAlpha);
            gl.DeleteVertexArray(_vaoOpaque);
            gl.DeleteVertexArray(_vaoAlpha);
            gl.DeleteTexture(_atlas);
        }
        catch (Exception)
        {
            // the context may already be gone
        }

        _initialised = false;
    }

    protected override void OnOpenGlRender(GlInterface gl, int fb)
    {
        if (_broken || !_initialised)
        {
            return;
        }

        PreviewScene? scene = _pending;
        if (scene is null)
        {
            return;
        }

        try
        {
            _pending = null;
            double scaling = VisualRoot?.RenderScaling ?? 1.0;
            int width = Math.Max(1, (int)(Bounds.Width * scaling));
            int height = Math.Max(1, (int)(Bounds.Height * scaling));

            gl.Viewport(0, 0, width, height);
            gl.ClearColor(
                scene.Background.R / 255f,
                scene.Background.G / 255f,
                scene.Background.B / 255f,
                1f);
            gl.Clear(GlColorBufferBit | GlDepthBufferBit);

            PreviewProjection? projection = PreviewProjection.Compute(scene);
            if (projection is null)
            {
                FrameDrawn?.Invoke(this, EventArgs.Empty);
                return;
            }

            // The camera is framed in scene pixels, so the ndc conversion must
            // use the same size, not the device pixels of the viewport: with a
            // 150% screen scale the model was drawn two thirds of its size.
            int sceneWidth = Math.Max(1, scene.Width);
            int sceneHeight = Math.Max(1, scene.Height);
            PreviewGeometry geometry = PreviewGeometry.Build(scene, projection);
            _opaque = geometry.BuildVertices(geometry.Opaque, sceneWidth, sceneHeight, flipY: true, zeroToOne: false);
            _alpha = geometry.BuildVertices(geometry.Alpha, sceneWidth, sceneHeight, flipY: true, zeroToOne: false);
            _alphaFactor = geometry.AlphaFactor;
            UploadAtlas(gl, geometry.BuildAtlas(scene), geometry.AtlasSize);
            Draw(gl);
            FrameDrawn?.Invoke(this, EventArgs.Empty);
        }
        catch (Exception exception)
        {
            _broken = true;
            LastError = exception.Message;
            Log.Warn("GPU preview render failed: " + exception.Message + " (falling back)");
            FrameFailed?.Invoke(this, EventArgs.Empty);
        }
    }

    private void UploadAtlas(GlInterface gl, byte[] atlas, int size)
    {
        gl.ActiveTexture(GlTexture0);
        gl.BindTexture(GlTexture2D, _atlas);
        gl.TexParameteri(GlTexture2D, GlTextureMinFilter, GlNearest);
        gl.TexParameteri(GlTexture2D, GlTextureMagFilter, GlNearest);
        gl.TexParameteri(GlTexture2D, GlTextureWrapS, GlClampToEdge);
        gl.TexParameteri(GlTexture2D, GlTextureWrapT, GlClampToEdge);
        unsafe
        {
            fixed (byte* data = atlas)
            {
                gl.TexImage2D(GlTexture2D, 0, GlRgba, size, size, 0, GlRgba, GlUnsignedByte, (IntPtr)data);
            }
        }
    }

    private void Draw(GlInterface gl)
    {
        gl.Enable(GlDepthTest);
        gl.DepthFunc(GlLess);
        gl.UseProgram(_program);
        gl.Uniform1f(_uniformAlpha, _alphaFactor);
        gl.ActiveTexture(GlTexture0);
        gl.BindTexture(GlTexture2D, _atlas);

        if (_opaque.Length > 0)
        {
            DrawBatch(gl, _vaoOpaque, _vboOpaque, _opaque);
        }

        if (_alpha.Length > 0)
        {
            gl.Enable(GlBlend);
            BlendFunc(gl);
            gl.DepthMask(0);
            DrawBatch(gl, _vaoAlpha, _vboAlpha, _alpha);
            gl.DepthMask(1);
            gl.Disable(GlBlend);
        }

        gl.Disable(GlDepthTest);
        gl.BindVertexArray(0);
    }

    private static void DrawBatch(GlInterface gl, int vao, int vbo, float[] data)
    {
        gl.BindVertexArray(vao);
        gl.BindBuffer(GlArrayBuffer, vbo);
        unsafe
        {
            fixed (float* pointer = data)
            {
                gl.BufferData(
                    GlArrayBuffer,
                    (IntPtr)(data.Length * sizeof(float)),
                    (IntPtr)pointer,
                    GlDynamicDraw);
            }
        }

        const int stride = FloatsPerVertex * sizeof(float);
        gl.EnableVertexAttribArray(0);
        gl.VertexAttribPointer(0, 2, GlFloat, 0, stride, IntPtr.Zero);
        gl.EnableVertexAttribArray(1);
        gl.VertexAttribPointer(1, 1, GlFloat, 0, stride, (IntPtr)(2 * sizeof(float)));
        gl.EnableVertexAttribArray(2);
        gl.VertexAttribPointer(2, 2, GlFloat, 0, stride, (IntPtr)(3 * sizeof(float)));
        gl.EnableVertexAttribArray(3);
        gl.VertexAttribPointer(3, 2, GlFloat, 0, stride, (IntPtr)(5 * sizeof(float)));
        gl.EnableVertexAttribArray(4);
        gl.VertexAttribPointer(4, 1, GlFloat, 0, stride, (IntPtr)(7 * sizeof(float)));
        gl.EnableVertexAttribArray(5);
        gl.VertexAttribPointer(5, 1, GlFloat, 0, stride, (IntPtr)(8 * sizeof(float)));
        gl.DrawArrays(GlTriangles, 0, data.Length / FloatsPerVertex);
    }

    private static int BuildProgram(GlInterface gl)
    {
        string version = gl.Version ?? string.Empty;
        bool es = version.Contains("ES", StringComparison.OrdinalIgnoreCase);
        string header = es
            ? "#version 300 es\nprecision highp float;\n"
            : "#version 330 core\n";
        string vertex = header + """
            layout(location = 0) in vec2 aPos;
            layout(location = 1) in float aDepth;
            layout(location = 2) in vec2 aUv;
            layout(location = 3) in vec2 aTile;
            layout(location = 4) in float aSpan;
            layout(location = 5) in float aShade;
            out vec2 vUv;
            out vec2 vTile;
            out float vSpan;
            out float vShade;
            void main() {
                gl_Position = vec4(aPos, aDepth, 1.0);
                vUv = aUv;
                vTile = aTile;
                vSpan = aSpan;
                vShade = aShade;
            }
            """;
        string fragment = header + """
            in vec2 vUv;
            in vec2 vTile;
            in float vSpan;
            in float vShade;
            uniform sampler2D uAtlas;
            uniform float uAlpha;
            out vec4 oColor;
            void main() {
                vec2 local = fract(vUv);
                vec2 uv = vTile + (local * vSpan);
                vec4 texel = texture(uAtlas, uv);
                vec3 rgb = texel.rgb * vShade;
                float alpha = texel.a * uAlpha;
                if (vTile.x < 0.001 && vTile.y < 0.001) {
                    alpha = 1.0;
                    rgb = texel.rgb;
                }
                oColor = vec4(rgb, alpha);
            }
            """;

        int vs = gl.CreateShader(GlVertexShader);
        string? error = gl.CompileShaderAndGetError(vs, vertex);
        if (error is not null)
        {
            throw new InvalidOperationException("vertex shader: " + error);
        }

        int fs = gl.CreateShader(GlFragmentShader);
        error = gl.CompileShaderAndGetError(fs, fragment);
        if (error is not null)
        {
            throw new InvalidOperationException("fragment shader: " + error);
        }

        int program = gl.CreateProgram();
        gl.AttachShader(program, vs);
        gl.AttachShader(program, fs);
        error = gl.LinkProgramAndGetError(program);
        if (error is not null)
        {
            throw new InvalidOperationException("link: " + error);
        }

        return program;
    }

    private static void BlendFunc(GlInterface gl)
    {
        IntPtr address = gl.GetProcAddress("glBlendFunc");
        if (address == IntPtr.Zero)
        {
            return;
        }

        var blend = System.Runtime.InteropServices.Marshal
            .GetDelegateForFunctionPointer<BlendFuncDelegate>(address);
        blend(GlSrcAlpha, GlOneMinusSrcAlpha);
    }

    private delegate void BlendFuncDelegate(int source, int destination);
}
