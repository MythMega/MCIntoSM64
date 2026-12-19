using System.Runtime.InteropServices;
using MCintoSM64.Core.App;
using MCintoSM64.Core.Mesh;
using Silk.NET.Core.Native;
using Silk.NET.Vulkan;
using VkApi = Silk.NET.Vulkan.Vk;
using Buffer = Silk.NET.Vulkan.Buffer;

namespace MCintoSM64.Core.Render;

/// <summary>
/// Offscreen Vulkan preview. The camera stays on the CPU (<see cref="PreviewProjection"/>),
/// as in the OpenGL and software paths, so all three renderers frame the model
/// the same way and the marker overlay stays correct. Geometry is one vertex
/// buffer per layer (opaque, then blended), drawn from a small texture atlas.
///
/// The frame goes to a Vulkan image and is copied back to memory: the editor
/// then shows it like any software frame, so no window system integration is
/// needed and the same code runs headless in <c>mcintosm64</c>.
/// </summary>
public sealed unsafe class VulkanPreviewRenderer : IPreviewRenderer, IDisposable
{
    private const int TileSize = 16;

    // vertex layout: ndc(2) depth(1) uv(2) tileOrigin(2) tileSpan(1) shade(1)
    private const int FloatsPerVertex = 9;
    private const int BytesPerVertex = FloatsPerVertex * sizeof(float);

    private static readonly Lazy<bool> DeviceProbe = new(Probe);

    private readonly VkApi _vk = VkApi.GetApi();

    private Instance _instance;
    private PhysicalDevice _physical;
    private Device _device;
    private Queue _queue;
    private uint _queueFamily;
    private CommandPool _commandPool;
    private CommandBuffer _commands;
    private bool _disposed;

    private RenderPass _renderPass;
    private Image _colorImage;
    private DeviceMemory _colorMemory;
    private ImageView _colorView;
    private Image _depthImage;
    private DeviceMemory _depthMemory;
    private ImageView _depthView;
    private Framebuffer _framebuffer;
    private bool _targetReady;
    private int _width;
    private int _height;

    private DescriptorSetLayout _setLayout;
    private DescriptorPool _descriptorPool;
    private DescriptorSet _descriptorSet;
    private PipelineLayout _pipelineLayout;
    private Pipeline _opaquePipeline;
    private Pipeline _alphaPipeline;
    private bool _pipelineReady;

    private Buffer _opaqueBuffer;
    private DeviceMemory _opaqueMemory;
    private int _opaqueCapacity;
    private Buffer _alphaBuffer;
    private DeviceMemory _alphaMemory;
    private int _alphaCapacity;
    private float[] _opaqueData = Array.Empty<float>();
    private float[] _alphaData = Array.Empty<float>();

    private Image _atlasImage;
    private DeviceMemory _atlasMemory;
    private ImageView _atlasView;
    private Sampler _sampler;
    private readonly List<string> _tileNames = new();
    private bool _atlasReady;

    private Buffer _readback;
    private DeviceMemory _readbackMemory;
    private ulong _readbackSize;

    public RenderBackend Backend => RenderBackend.Vulkan;

    /// <summary>CPU geometry build of the last frame, in milliseconds.</summary>
    public double LastGeometryMs { get; private set; }

    /// <summary>Upload, draw and wait of the last frame, in milliseconds.</summary>
    public double LastGpuMs { get; private set; }

    /// <summary>Copy back to memory of the last frame, in milliseconds.</summary>
    public double LastReadbackMs { get; private set; }

    /// <summary>Adapter name, for the status line.</summary>
    public string AdapterName { get; private set; } = "Vulkan";

    /// <summary>True when a Vulkan device can be created on this machine.</summary>
    public static bool IsAvailable => DeviceProbe.Value;

    public Task<PreviewResult> RenderAsync(PreviewScene scene, CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        var watch = System.Diagnostics.Stopwatch.StartNew();
        TextureImage image = Render(scene);
        return Task.FromResult(new PreviewResult(image, Backend, watch.Elapsed.TotalMilliseconds));
    }

    public static TextureImage RenderScene(PreviewScene scene, out double milliseconds)
    {
        using var renderer = new VulkanPreviewRenderer();
        var watch = System.Diagnostics.Stopwatch.StartNew();
        TextureImage image = renderer.Render(scene);
        milliseconds = watch.Elapsed.TotalMilliseconds;
        return image;
    }

    // -----------------------------------------------------------------------
    // frame
    // -----------------------------------------------------------------------

    private readonly object _gate = new();
    private string _frameSignature = "";
    private TextureImage? _lastFrame;

    public TextureImage Render(PreviewScene scene)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        lock (_gate)
        {
            // The editor re-renders after every change, and many of those
            // changes do not move the camera or the mesh: reuse the frame then.
            string signature = Signature(scene);
            if (signature == _frameSignature && _lastFrame is not null)
            {
                return _lastFrame;
            }

            TextureImage frame = RenderFrame(scene);
            _frameSignature = signature;
            _lastFrame = frame;
            return frame;
        }
    }

    private static string Signature(PreviewScene scene) => string.Join(
        "|",
        scene.Width,
        scene.Height,
        scene.Yaw.ToString("R"),
        scene.Pitch.ToString("R"),
        scene.Zoom.ToString("R"),
        scene.PanX.ToString("R"),
        scene.PanY.ToString("R"),
        scene.LayerMin,
        scene.LayerMax,
        scene.ShowGrid,
        scene.TexturesEnabled,
        scene.Textures.Count,
        scene.AlphaFactor.ToString("R"),
        scene.Background.R, scene.Background.G, scene.Background.B,
        System.Runtime.CompilerServices.RuntimeHelpers.GetHashCode(scene.Faces),
        System.Runtime.CompilerServices.RuntimeHelpers.GetHashCode(scene.Textures));

    private TextureImage RenderFrame(PreviewScene scene)
    {
        EnsureDevice();

        int width = Math.Max(1, scene.Width);
        int height = Math.Max(1, scene.Height);
        EnsureTarget(width, height);

        var background = new TextureImage(width, height, new byte[width * height * 4]);
        Fill(background.Rgba, scene.Background);

        PreviewProjection? projection = PreviewProjection.Compute(scene);
        if (projection is null)
        {
            return background;
        }

        var watch = System.Diagnostics.Stopwatch.StartNew();
        BuildGeometry(scene, projection, width, height);
        EnsurePipeline();
        EnsureAtlas();
        UploadVertices();
        LastGeometryMs = watch.Elapsed.TotalMilliseconds;

        watch.Restart();
        RecordAndSubmit(scene, width, height);
        LastGpuMs = watch.Elapsed.TotalMilliseconds;

        watch.Restart();
        TextureImage frame = ReadPixels(width, height);
        LastReadbackMs = watch.Elapsed.TotalMilliseconds;
        return frame;
    }

    private void BuildGeometry(PreviewScene scene, PreviewProjection projection, int width, int height)
    {
        _textured = scene.TexturesEnabled && scene.Textures.Count > 0;
        PreviewGeometry geometry = PreviewGeometry.Build(scene, projection);
        _geometry = geometry;

        // Vulkan clip space keeps z in [0, 1] and its ndc y points down, so the
        // shared builder runs with the OpenGL flags turned off.
        _opaqueData = geometry.BuildVertices(geometry.Opaque, width, height, flipY: false, zeroToOne: true);
        _alphaData = geometry.BuildVertices(geometry.Alpha, width, height, flipY: false, zeroToOne: true);
        _alphaFactor = geometry.AlphaFactor;

        string signature = geometry.AtlasColumns + "|" + _textured + "|" + string.Join(",", geometry.TileNames);
        if (signature != _atlasSignature)
        {
            _atlasSignature = signature;
            _atlasReady = false;
            _atlasPixels = geometry.BuildAtlas(scene);
            _atlasSize = geometry.AtlasSize;
        }
    }

    private string _atlasSignature = "";

    private float _alphaFactor = 0.55f;

    private bool _textured;

    private PreviewGeometry? _geometry;

    private byte[] _atlasPixels = Array.Empty<byte>();

    private int _atlasSize = PreviewGeometry.TileSize * 2;

    // -----------------------------------------------------------------------
    // device and resources
    // -----------------------------------------------------------------------

    private static bool Probe()
    {
        try
        {
            VkApi vk = VkApi.GetApi();
            var application = new ApplicationInfo
            {
                SType = StructureType.ApplicationInfo,
                ApiVersion = Vk.Version11,
            };
            var createInfo = new InstanceCreateInfo
            {
                SType = StructureType.InstanceCreateInfo,
                PApplicationInfo = &application,
            };
            if (vk.CreateInstance(&createInfo, null, out Instance instance) != Result.Success)
            {
                return false;
            }

            try
            {
                uint count = 0;
                if (vk.EnumeratePhysicalDevices(instance, &count, null) != Result.Success || count == 0)
                {
                    return false;
                }

                return true;
            }
            finally
            {
                vk.DestroyInstance(instance, null);
            }
        }
        catch (Exception)
        {
            return false;
        }
    }

    private void EnsureDevice()
    {
        if (_device.Handle != 0)
        {
            return;
        }

        var application = new ApplicationInfo
        {
            SType = StructureType.ApplicationInfo,
            ApiVersion = Vk.Version11,
        };
        var createInfo = new InstanceCreateInfo
        {
            SType = StructureType.InstanceCreateInfo,
            PApplicationInfo = &application,
        };
        Check(_vk.CreateInstance(&createInfo, null, out _instance), "vkCreateInstance");

        uint count = 0;
        Check(_vk.EnumeratePhysicalDevices(_instance, &count, null), "vkEnumeratePhysicalDevices");
        if (count == 0)
        {
            throw new InvalidOperationException("no Vulkan device");
        }

        var devices = new PhysicalDevice[count];
        fixed (PhysicalDevice* pointer = devices)
        {
            Check(_vk.EnumeratePhysicalDevices(_instance, &count, pointer), "vkEnumeratePhysicalDevices(list)");
        }

        // prefer a discrete GPU, then anything that has a graphics queue
        uint bestFamily = uint.MaxValue;
        foreach (PhysicalDevice candidate in devices)
        {
            uint familyCount = 0;
            _vk.GetPhysicalDeviceQueueFamilyProperties(candidate, &familyCount, null);
            var properties = new QueueFamilyProperties[familyCount];
            fixed (QueueFamilyProperties* pointer = properties)
            {
                _vk.GetPhysicalDeviceQueueFamilyProperties(candidate, &familyCount, pointer);
            }

            for (uint i = 0; i < familyCount; i++)
            {
                bool graphics = (properties[i].QueueFlags & QueueFlags.GraphicsBit) != 0;
                if (!graphics)
                {
                    continue;
                }

                bool discrete = false;
                _vk.GetPhysicalDeviceProperties(candidate, out PhysicalDeviceProperties deviceProperties);
                discrete = deviceProperties.DeviceType == PhysicalDeviceType.DiscreteGpu;
                if (_physical.Handle == 0 || (discrete && bestFamily == uint.MaxValue))
                {
                    _physical = candidate;
                    bestFamily = i;
                    if (discrete)
                    {
                        break;
                    }
                }
            }

            if (bestFamily != uint.MaxValue && _physical.Handle != 0)
            {
                break;
            }
        }

        if (_physical.Handle == 0)
        {
            throw new InvalidOperationException("no Vulkan device with a graphics queue");
        }

        _queueFamily = bestFamily;
        float priority = 1f;
        var queueInfo = new DeviceQueueCreateInfo
        {
            SType = StructureType.DeviceQueueCreateInfo,
            QueueFamilyIndex = _queueFamily,
            QueueCount = 1,
            PQueuePriorities = &priority,
        };
        var deviceInfo = new DeviceCreateInfo
        {
            SType = StructureType.DeviceCreateInfo,
            QueueCreateInfoCount = 1,
            PQueueCreateInfos = &queueInfo,
        };
        Check(_vk.CreateDevice(_physical, &deviceInfo, null, out _device), "vkCreateDevice");
        _vk.GetDeviceQueue(_device, _queueFamily, 0, out _queue);

        _vk.GetPhysicalDeviceProperties(_physical, out PhysicalDeviceProperties info);
        AdapterName = Marshal.PtrToStringAnsi((IntPtr)info.DeviceName) ?? "Vulkan";

        var poolInfo = new CommandPoolCreateInfo
        {
            SType = StructureType.CommandPoolCreateInfo,
            QueueFamilyIndex = _queueFamily,
            Flags = CommandPoolCreateFlags.ResetCommandBufferBit,
        };
        Check(_vk.CreateCommandPool(_device, &poolInfo, null, out _commandPool), "vkCreateCommandPool");
        var allocateInfo = new CommandBufferAllocateInfo
        {
            SType = StructureType.CommandBufferAllocateInfo,
            CommandPool = _commandPool,
            Level = CommandBufferLevel.Primary,
            CommandBufferCount = 1,
        };
        Check(_vk.AllocateCommandBuffers(_device, &allocateInfo, out _commands), "vkAllocateCommandBuffers");
    }

    private void EnsureTarget(int width, int height)
    {
        if (_targetReady && _width == width && _height == height)
        {
            return;
        }

        DestroyTarget();
        _width = width;
        _height = height;

        var colorUsage = ImageUsageFlags.ColorAttachmentBit | ImageUsageFlags.TransferSrcBit;
        _colorImage = CreateImage((uint)width, (uint)height, Format.R8G8B8A8Unorm, colorUsage,
            ImageTiling.Optimal, MemoryPropertyFlags.DeviceLocalBit,
            ImageAspectFlags.ColorBit, out _colorMemory);
        _colorView = CreateView(_colorImage, Format.R8G8B8A8Unorm, ImageAspectFlags.ColorBit);

        _depthImage = CreateImage((uint)width, (uint)height, Format.D32Sfloat, ImageUsageFlags.DepthStencilAttachmentBit,
            ImageTiling.Optimal, MemoryPropertyFlags.DeviceLocalBit,
            ImageAspectFlags.DepthBit, out _depthMemory);
        _depthView = CreateView(_depthImage, Format.D32Sfloat, ImageAspectFlags.DepthBit);

        var colorAttachment = new AttachmentDescription
        {
            Format = Format.R8G8B8A8Unorm,
            Samples = SampleCountFlags.Count1Bit,
            LoadOp = AttachmentLoadOp.Clear,
            StoreOp = AttachmentStoreOp.Store,
            StencilLoadOp = AttachmentLoadOp.DontCare,
            StencilStoreOp = AttachmentStoreOp.DontCare,
            // the pass always clears, so the previous layout is irrelevant
            InitialLayout = ImageLayout.Undefined,
            FinalLayout = ImageLayout.TransferSrcOptimal,
        };
        var depthAttachment = new AttachmentDescription
        {
            Format = Format.D32Sfloat,
            Samples = SampleCountFlags.Count1Bit,
            LoadOp = AttachmentLoadOp.Clear,
            StoreOp = AttachmentStoreOp.DontCare,
            StencilLoadOp = AttachmentLoadOp.DontCare,
            StencilStoreOp = AttachmentStoreOp.DontCare,
            InitialLayout = ImageLayout.Undefined,
            FinalLayout = ImageLayout.DepthStencilAttachmentOptimal,
        };

        var colorReference = new AttachmentReference
        {
            Attachment = 0,
            Layout = ImageLayout.ColorAttachmentOptimal,
        };
        var depthReference = new AttachmentReference
        {
            Attachment = 1,
            Layout = ImageLayout.DepthStencilAttachmentOptimal,
        };
        var attachments = stackalloc AttachmentDescription[2];
        attachments[0] = colorAttachment;
        attachments[1] = depthAttachment;
        var subpass = new SubpassDescription
        {
            PipelineBindPoint = PipelineBindPoint.Graphics,
            ColorAttachmentCount = 1,
            PColorAttachments = &colorReference,
            PDepthStencilAttachment = &depthReference,
        };
        var renderPassInfo = new RenderPassCreateInfo
        {
            SType = StructureType.RenderPassCreateInfo,
            AttachmentCount = 2,
            PAttachments = attachments,
            SubpassCount = 1,
            PSubpasses = &subpass,
        };
        Check(_vk.CreateRenderPass(_device, &renderPassInfo, null, out _renderPass), "vkCreateRenderPass");

        var views = stackalloc ImageView[2];
        views[0] = _colorView;
        views[1] = _depthView;
        var framebufferInfo = new FramebufferCreateInfo
        {
            SType = StructureType.FramebufferCreateInfo,
            RenderPass = _renderPass,
            AttachmentCount = 2,
            PAttachments = views,
            Width = (uint)width,
            Height = (uint)height,
            Layers = 1,
        };
        Check(_vk.CreateFramebuffer(_device, &framebufferInfo, null, out _framebuffer), "vkCreateFramebuffer");

        _pipelineReady = false;
        _targetReady = true;
    }

    private Image CreateImage(
        uint width, uint height, Format format, ImageUsageFlags usage, ImageTiling tiling,
        MemoryPropertyFlags properties, ImageAspectFlags aspect, out DeviceMemory memory)
    {
        var info = new ImageCreateInfo
        {
            SType = StructureType.ImageCreateInfo,
            ImageType = ImageType.Type2D,
            Extent = new Extent3D(width, height, 1),
            MipLevels = 1,
            ArrayLayers = 1,
            Format = format,
            Tiling = tiling,
            Usage = usage,
            Samples = SampleCountFlags.Count1Bit,
            SharingMode = SharingMode.Exclusive,
            InitialLayout = ImageLayout.Undefined,
        };
        Check(_vk.CreateImage(_device, &info, null, out Image image), "vkCreateImage");

        _vk.GetImageMemoryRequirements(_device, image, out MemoryRequirements requirements);
        var allocate = new MemoryAllocateInfo
        {
            SType = StructureType.MemoryAllocateInfo,
            AllocationSize = requirements.Size,
            MemoryTypeIndex = FindMemoryType(requirements.MemoryTypeBits, properties),
        };
        Check(_vk.AllocateMemory(_device, &allocate, null, out memory), "vkAllocateMemory(image)");
        Check(_vk.BindImageMemory(_device, image, memory, 0), "vkBindImageMemory");
        _ = aspect;
        return image;
    }

    private ImageView CreateView(Image image, Format format, ImageAspectFlags aspect)
    {
        var info = new ImageViewCreateInfo
        {
            SType = StructureType.ImageViewCreateInfo,
            Image = image,
            ViewType = ImageViewType.Type2D,
            Format = format,
            SubresourceRange = new ImageSubresourceRange
            {
                AspectMask = aspect,
                BaseMipLevel = 0,
                LevelCount = 1,
                BaseArrayLayer = 0,
                LayerCount = 1,
            },
        };
        Check(_vk.CreateImageView(_device, &info, null, out ImageView view), "vkCreateImageView");
        return view;
    }

    private uint FindMemoryType(uint mask, MemoryPropertyFlags properties)
    {
        _vk.GetPhysicalDeviceMemoryProperties(_physical, out PhysicalDeviceMemoryProperties memory);
        for (uint i = 0; i < memory.MemoryTypeCount; i++)
        {
            bool type = (mask & (1u << (int)i)) != 0;
            bool wanted = (memory.MemoryTypes[(int)i].PropertyFlags & properties) == properties;
            if (type && wanted)
            {
                return i;
            }
        }

        throw new InvalidOperationException("no suitable Vulkan memory type");
    }

    private Buffer CreateBuffer(ulong size, BufferUsageFlags usage, MemoryPropertyFlags properties, out DeviceMemory memory)
    {
        var info = new BufferCreateInfo
        {
            SType = StructureType.BufferCreateInfo,
            Size = size,
            Usage = usage,
            SharingMode = SharingMode.Exclusive,
        };
        Check(_vk.CreateBuffer(_device, &info, null, out Buffer buffer), "vkCreateBuffer");
        _vk.GetBufferMemoryRequirements(_device, buffer, out MemoryRequirements requirements);
        var allocate = new MemoryAllocateInfo
        {
            SType = StructureType.MemoryAllocateInfo,
            AllocationSize = requirements.Size,
            MemoryTypeIndex = FindMemoryType(requirements.MemoryTypeBits, properties),
        };
        Check(_vk.AllocateMemory(_device, &allocate, null, out memory), "vkAllocateMemory(buffer)");
        Check(_vk.BindBufferMemory(_device, buffer, memory, 0), "vkBindBufferMemory");
        return buffer;
    }

    private void EnsurePipeline()
    {
        if (_pipelineReady)
        {
            return;
        }

        var binding = new DescriptorSetLayoutBinding
        {
            Binding = 0,
            DescriptorType = DescriptorType.CombinedImageSampler,
            DescriptorCount = 1,
            StageFlags = ShaderStageFlags.FragmentBit,
        };
        var setInfo = new DescriptorSetLayoutCreateInfo
        {
            SType = StructureType.DescriptorSetLayoutCreateInfo,
            BindingCount = 1,
            PBindings = &binding,
        };
        Check(_vk.CreateDescriptorSetLayout(_device, &setInfo, null, out _setLayout), "vkCreateDescriptorSetLayout");

        var push = new PushConstantRange
        {
            StageFlags = ShaderStageFlags.FragmentBit,
            Offset = 0,
            Size = sizeof(float),
        };
        DescriptorSetLayout setLayout = _setLayout;
        var layoutInfo = new PipelineLayoutCreateInfo
        {
            SType = StructureType.PipelineLayoutCreateInfo,
            SetLayoutCount = 1,
            PSetLayouts = &setLayout,
            PushConstantRangeCount = 1,
            PPushConstantRanges = &push,
        };
        Check(_vk.CreatePipelineLayout(_device, &layoutInfo, null, out _pipelineLayout), "vkCreatePipelineLayout");

        if (_descriptorPool.Handle == 0)
        {
            var poolSize = new DescriptorPoolSize
            {
                Type = DescriptorType.CombinedImageSampler,
                DescriptorCount = 2,
            };
            var poolInfo = new DescriptorPoolCreateInfo
            {
                SType = StructureType.DescriptorPoolCreateInfo,
                MaxSets = 1,
                PoolSizeCount = 1,
                PPoolSizes = &poolSize,
            };
            Check(_vk.CreateDescriptorPool(_device, &poolInfo, null, out _descriptorPool), "vkCreateDescriptorPool");
            var allocate = new DescriptorSetAllocateInfo
            {
                SType = StructureType.DescriptorSetAllocateInfo,
                DescriptorPool = _descriptorPool,
                DescriptorSetCount = 1,
                PSetLayouts = &setLayout,
            };
            Check(_vk.AllocateDescriptorSets(_device, &allocate, out _descriptorSet), "vkAllocateDescriptorSets");
        }

        _opaquePipeline = CreatePipeline(blend: false);
        _alphaPipeline = CreatePipeline(blend: true);
        _pipelineReady = true;
    }

    private Pipeline CreatePipeline(bool blend)
    {
        ShaderModule vertexModule = CreateShaderModule(PreviewShaders.Vertex);
        ShaderModule fragmentModule = CreateShaderModule(PreviewShaders.Fragment);
        try
        {
            var stageNames = stackalloc byte*[2];
            stageNames[0] = (byte*)SilkMarshal.StringToPtr("main");
            stageNames[1] = (byte*)SilkMarshal.StringToPtr("main");
            try
            {
                var stages = stackalloc PipelineShaderStageCreateInfo[2];
                stages[0] = new PipelineShaderStageCreateInfo
                {
                    SType = StructureType.PipelineShaderStageCreateInfo,
                    Stage = ShaderStageFlags.VertexBit,
                    Module = vertexModule,
                    PName = stageNames[0],
                };
                stages[1] = new PipelineShaderStageCreateInfo
                {
                    SType = StructureType.PipelineShaderStageCreateInfo,
                    Stage = ShaderStageFlags.FragmentBit,
                    Module = fragmentModule,
                    PName = stageNames[1],
                };

                var binding = new VertexInputBindingDescription
                {
                    Binding = 0,
                    Stride = (uint)BytesPerVertex,
                    InputRate = VertexInputRate.Vertex,
                };
                var attributes = stackalloc VertexInputAttributeDescription[6];
                attributes[0] = new VertexInputAttributeDescription { Location = 0, Binding = 0, Format = Format.R32G32Sfloat, Offset = 0 };
                attributes[1] = new VertexInputAttributeDescription { Location = 1, Binding = 0, Format = Format.R32Sfloat, Offset = 2 * sizeof(float) };
                attributes[2] = new VertexInputAttributeDescription { Location = 2, Binding = 0, Format = Format.R32G32Sfloat, Offset = 3 * sizeof(float) };
                attributes[3] = new VertexInputAttributeDescription { Location = 3, Binding = 0, Format = Format.R32G32Sfloat, Offset = 5 * sizeof(float) };
                attributes[4] = new VertexInputAttributeDescription { Location = 4, Binding = 0, Format = Format.R32Sfloat, Offset = 7 * sizeof(float) };
                attributes[5] = new VertexInputAttributeDescription { Location = 5, Binding = 0, Format = Format.R32Sfloat, Offset = 8 * sizeof(float) };

                var vertexInput = new PipelineVertexInputStateCreateInfo
                {
                    SType = StructureType.PipelineVertexInputStateCreateInfo,
                    VertexBindingDescriptionCount = 1,
                    PVertexBindingDescriptions = &binding,
                    VertexAttributeDescriptionCount = 6,
                    PVertexAttributeDescriptions = attributes,
                };
                var inputAssembly = new PipelineInputAssemblyStateCreateInfo
                {
                    SType = StructureType.PipelineInputAssemblyStateCreateInfo,
                    Topology = PrimitiveTopology.TriangleList,
                };

                var viewport = new Viewport
                {
                    X = 0,
                    Y = 0,
                    Width = _width,
                    Height = _height,
                    MinDepth = 0,
                    MaxDepth = 1,
                };
                var scissor = new Rect2D
                {
                    Offset = new Offset2D(),
                    Extent = new Extent2D((uint)_width, (uint)_height),
                };
                var viewportState = new PipelineViewportStateCreateInfo
                {
                    SType = StructureType.PipelineViewportStateCreateInfo,
                    ViewportCount = 1,
                    PViewports = &viewport,
                    ScissorCount = 1,
                    PScissors = &scissor,
                };

                var rasterization = new PipelineRasterizationStateCreateInfo
                {
                    SType = StructureType.PipelineRasterizationStateCreateInfo,
                    PolygonMode = PolygonMode.Fill,
                    // the CPU already removed back faces
                    CullMode = CullModeFlags.None,
                    FrontFace = FrontFace.CounterClockwise,
                    LineWidth = 1,
                };
                var multisample = new PipelineMultisampleStateCreateInfo
                {
                    SType = StructureType.PipelineMultisampleStateCreateInfo,
                    RasterizationSamples = SampleCountFlags.Count1Bit,
                };
                var depthStencil = new PipelineDepthStencilStateCreateInfo
                {
                    SType = StructureType.PipelineDepthStencilStateCreateInfo,
                    DepthTestEnable = true,
                    // the blended layer only tests: writing depth there would
                    // hide the faces behind it
                    DepthWriteEnable = !blend,
                    DepthCompareOp = CompareOp.Less,
                };

                var blendAttachment = new PipelineColorBlendAttachmentState
                {
                    BlendEnable = blend,
                    SrcColorBlendFactor = BlendFactor.SrcAlpha,
                    DstColorBlendFactor = BlendFactor.OneMinusSrcAlpha,
                    ColorBlendOp = BlendOp.Add,
                    SrcAlphaBlendFactor = BlendFactor.SrcAlpha,
                    DstAlphaBlendFactor = BlendFactor.OneMinusSrcAlpha,
                    AlphaBlendOp = BlendOp.Add,
                    ColorWriteMask = ColorComponentFlags.RBit | ColorComponentFlags.GBit
                        | ColorComponentFlags.BBit | ColorComponentFlags.ABit,
                };
                var colorBlend = new PipelineColorBlendStateCreateInfo
                {
                    SType = StructureType.PipelineColorBlendStateCreateInfo,
                    AttachmentCount = 1,
                    PAttachments = &blendAttachment,
                };

                var pipelineInfo = new GraphicsPipelineCreateInfo
                {
                    SType = StructureType.GraphicsPipelineCreateInfo,
                    StageCount = 2,
                    PStages = stages,
                    PVertexInputState = &vertexInput,
                    PInputAssemblyState = &inputAssembly,
                    PViewportState = &viewportState,
                    PRasterizationState = &rasterization,
                    PMultisampleState = &multisample,
                    PDepthStencilState = &depthStencil,
                    PColorBlendState = &colorBlend,
                    Layout = _pipelineLayout,
                    RenderPass = _renderPass,
                    Subpass = 0,
                };
                Check(_vk.CreateGraphicsPipelines(_device, default, 1, &pipelineInfo, null, out Pipeline pipeline),
                    "vkCreateGraphicsPipelines");
                return pipeline;
            }
            finally
            {
                SilkMarshal.Free((nint)stageNames[0]);
                SilkMarshal.Free((nint)stageNames[1]);
            }
        }
        finally
        {
            _vk.DestroyShaderModule(_device, vertexModule, null);
            _vk.DestroyShaderModule(_device, fragmentModule, null);
        }
    }

    private ShaderModule CreateShaderModule(byte[] code)
    {
        var info = new ShaderModuleCreateInfo
        {
            SType = StructureType.ShaderModuleCreateInfo,
            CodeSize = (nuint)code.Length,
        };
        fixed (byte* pointer = code)
        {
            info.PCode = (uint*)pointer;
            Check(_vk.CreateShaderModule(_device, &info, null, out ShaderModule module), "vkCreateShaderModule");
            return module;
        }
    }

    private void EnsureAtlas()
    {
        if (_atlasReady)
        {
            return;
        }

        int size = Math.Max(1, _geometry?.AtlasSize ?? _atlasSize);
        byte[] pixels = _atlasPixels;
        if (pixels.Length != size * size * 4)
        {
            // no geometry yet: a single grey tile keeps the sampler valid
            pixels = new byte[size * size * 4];
            for (int i = 0; i < pixels.Length; i += 4)
            {
                pixels[i] = 70;
                pixels[i + 1] = 78;
                pixels[i + 2] = 92;
                pixels[i + 3] = 255;
            }
        }

        ulong bytes = (ulong)pixels.Length;
        Buffer staging = CreateBuffer(bytes, BufferUsageFlags.TransferSrcBit,
            MemoryPropertyFlags.HostVisibleBit | MemoryPropertyFlags.HostCoherentBit, out DeviceMemory stagingMemory);
        try
        {
            void* pointer;
            Check(_vk.MapMemory(_device, stagingMemory, 0, bytes, 0, &pointer), "vkMapMemory");
            Marshal.Copy(pixels, 0, (IntPtr)pointer, pixels.Length);
            _vk.UnmapMemory(_device, stagingMemory);

            _atlasImage = CreateImage((uint)size, (uint)size, Format.R8G8B8A8Unorm,
                ImageUsageFlags.SampledBit | ImageUsageFlags.TransferDstBit,
                ImageTiling.Optimal, MemoryPropertyFlags.DeviceLocalBit,
                ImageAspectFlags.ColorBit, out _atlasMemory);
            _atlasView = CreateView(_atlasImage, Format.R8G8B8A8Unorm, ImageAspectFlags.ColorBit);

            _vk.ResetCommandPool(_device, _commandPool, 0);
            var begin = new CommandBufferBeginInfo { SType = StructureType.CommandBufferBeginInfo };
            Check(_vk.BeginCommandBuffer(_commands, &begin), "vkBeginCommandBuffer");

            var toTransfer = Barrier(_atlasImage, ImageLayout.Undefined, ImageLayout.TransferDstOptimal);
            _vk.CmdPipelineBarrier(_commands, PipelineStageFlags.TopOfPipeBit, PipelineStageFlags.TransferBit,
                0, 0, null, 0, null, 1, &toTransfer);

            var copy = new BufferImageCopy
            {
                BufferOffset = 0,
                BufferRowLength = 0,
                BufferImageHeight = 0,
                ImageSubresource = new ImageSubresourceLayers
                {
                    AspectMask = ImageAspectFlags.ColorBit,
                    MipLevel = 0,
                    BaseArrayLayer = 0,
                    LayerCount = 1,
                },
                ImageExtent = new Extent3D((uint)size, (uint)size, 1),
            };
            _vk.CmdCopyBufferToImage(_commands, staging, _atlasImage, ImageLayout.TransferDstOptimal, 1, &copy);

            // GENERAL is a valid sampling layout and keeps the transitions simple
            var toGeneral = Barrier(_atlasImage, ImageLayout.TransferDstOptimal, ImageLayout.General,
                AccessFlags.TransferWriteBit, AccessFlags.ShaderReadBit);
            _vk.CmdPipelineBarrier(_commands, PipelineStageFlags.TransferBit, PipelineStageFlags.FragmentShaderBit,
                0, 0, null, 0, null, 1, &toGeneral);
            Check(_vk.EndCommandBuffer(_commands), "vkEndCommandBuffer");
            SubmitAndWait();
        }
        finally
        {
            _vk.DestroyBuffer(_device, staging, null);
            _vk.FreeMemory(_device, stagingMemory, null);
        }

        if (_sampler.Handle == 0)
        {
            var samplerInfo = new SamplerCreateInfo
            {
                SType = StructureType.SamplerCreateInfo,
                MagFilter = Filter.Nearest,
                MinFilter = Filter.Nearest,
                AddressModeU = SamplerAddressMode.ClampToEdge,
                AddressModeV = SamplerAddressMode.ClampToEdge,
                AddressModeW = SamplerAddressMode.ClampToEdge,
                MipmapMode = SamplerMipmapMode.Nearest,
                MaxLod = 1,
            };
            Check(_vk.CreateSampler(_device, &samplerInfo, null, out _sampler), "vkCreateSampler");
        }

        var imageInfo = new DescriptorImageInfo
        {
            Sampler = _sampler,
            ImageView = _atlasView,
            ImageLayout = ImageLayout.General,
        };
        var descriptor = new WriteDescriptorSet
        {
            SType = StructureType.WriteDescriptorSet,
            DstSet = _descriptorSet,
            DstBinding = 0,
            DescriptorCount = 1,
            DescriptorType = DescriptorType.CombinedImageSampler,
            PImageInfo = &imageInfo,
        };
        _vk.UpdateDescriptorSets(_device, 1, &descriptor, 0, null);
        _atlasReady = true;
    }

    private static ImageMemoryBarrier Barrier(
        Image image, ImageLayout from, ImageLayout to,
        AccessFlags srcAccess = 0, AccessFlags dstAccess = 0) =>
        new()
        {
            SType = StructureType.ImageMemoryBarrier,
            SrcAccessMask = srcAccess,
            DstAccessMask = dstAccess,
            OldLayout = from,
            NewLayout = to,
            SrcQueueFamilyIndex = Vk.QueueFamilyIgnored,
            DstQueueFamilyIndex = Vk.QueueFamilyIgnored,
            Image = image,
            SubresourceRange = new ImageSubresourceRange
            {
                AspectMask = ImageAspectFlags.ColorBit,
                BaseMipLevel = 0,
                LevelCount = 1,
                BaseArrayLayer = 0,
                LayerCount = 1,
            },
        };

    private void UploadVertices()
    {
        if (_opaqueData.Length > 0)
        {
            (_opaqueBuffer, _opaqueMemory, _opaqueCapacity) = UploadBuffer(
                _opaqueData, _opaqueBuffer, _opaqueMemory, _opaqueCapacity);
        }

        if (_alphaData.Length > 0)
        {
            (_alphaBuffer, _alphaMemory, _alphaCapacity) = UploadBuffer(
                _alphaData, _alphaBuffer, _alphaMemory, _alphaCapacity);
        }
    }

    private (Buffer Buffer, DeviceMemory Memory, int Capacity) UploadBuffer(
        float[] data, Buffer buffer, DeviceMemory memory, int capacity)
    {
        if (buffer.Handle == 0 || capacity < data.Length)
        {
            if (buffer.Handle != 0)
            {
                _vk.DestroyBuffer(_device, buffer, null);
                _vk.FreeMemory(_device, memory, null);
            }

            int next = Math.Max(data.Length * 2, 4096);
            buffer = CreateBuffer((ulong)next * (ulong)sizeof(float), BufferUsageFlags.VertexBufferBit,
                MemoryPropertyFlags.HostVisibleBit | MemoryPropertyFlags.HostCoherentBit, out memory);
            capacity = next;
        }

        void* pointer;
        Check(_vk.MapMemory(_device, memory, 0, (ulong)data.Length * sizeof(float), 0, &pointer), "vkMapMemory");
        try
        {
            fixed (float* source = data)
            {
                System.Buffer.MemoryCopy(source, pointer, (long)data.Length * sizeof(float), (long)data.Length * sizeof(float));
            }
        }
        finally
        {
            _vk.UnmapMemory(_device, memory);
        }

        return (buffer, memory, capacity);
    }

    private void RecordAndSubmit(PreviewScene scene, int width, int height)
    {
        _vk.ResetCommandPool(_device, _commandPool, 0);
        var begin = new CommandBufferBeginInfo { SType = StructureType.CommandBufferBeginInfo };
        Check(_vk.BeginCommandBuffer(_commands, &begin), "vkBeginCommandBuffer");

        var clear = new ClearValue();
        clear.Color.Float32_0 = scene.Background.R / 255f;
        clear.Color.Float32_1 = scene.Background.G / 255f;
        clear.Color.Float32_2 = scene.Background.B / 255f;
        clear.Color.Float32_3 = 1f;
        var depthClear = new ClearValue();
        depthClear.DepthStencil.Depth = 1f;

        var clears = stackalloc ClearValue[2];
        clears[0] = clear;
        clears[1] = depthClear;
        var passInfo = new RenderPassBeginInfo
        {
            SType = StructureType.RenderPassBeginInfo,
            RenderPass = _renderPass,
            Framebuffer = _framebuffer,
            RenderArea = new Rect2D { Offset = new Offset2D(), Extent = new Extent2D((uint)width, (uint)height) },
            ClearValueCount = 2,
            PClearValues = clears,
        };
        _vk.CmdBeginRenderPass(_commands, &passInfo, SubpassContents.Inline);

        var viewport = new Viewport { Width = width, Height = height, MinDepth = 0, MaxDepth = 1 };
        var scissor = new Rect2D { Extent = new Extent2D((uint)width, (uint)height) };
        _vk.CmdSetViewport(_commands, 0, 1, &viewport);
        _vk.CmdSetScissor(_commands, 0, 1, &scissor);

        DescriptorSet descriptorSet = _descriptorSet;
        _vk.CmdBindDescriptorSets(_commands, PipelineBindPoint.Graphics, _pipelineLayout, 0, 1, &descriptorSet, 0, null);
        float alpha = 1f;
        DrawLayer(_opaquePipeline, _opaqueBuffer, _opaqueData.Length, ref alpha);
        float blendScale = _alphaFactor;
        DrawLayer(_alphaPipeline, _alphaBuffer, _alphaData.Length, ref blendScale);

        _vk.CmdEndRenderPass(_commands);

        EnsureReadback((ulong)width * (ulong)height * 4u);
        var toTransfer = Barrier(_colorImage, ImageLayout.TransferSrcOptimal, ImageLayout.TransferSrcOptimal,
            AccessFlags.ColorAttachmentWriteBit, AccessFlags.TransferReadBit);
        _vk.CmdPipelineBarrier(_commands, PipelineStageFlags.ColorAttachmentOutputBit, PipelineStageFlags.TransferBit,
            0, 0, null, 0, null, 1, &toTransfer);

        var region = new BufferImageCopy
        {
            BufferOffset = 0,
            BufferRowLength = 0,
            BufferImageHeight = 0,
            ImageSubresource = new ImageSubresourceLayers
            {
                AspectMask = ImageAspectFlags.ColorBit,
                MipLevel = 0,
                BaseArrayLayer = 0,
                LayerCount = 1,
            },
            ImageExtent = new Extent3D((uint)width, (uint)height, 1),
        };
        _vk.CmdCopyImageToBuffer(_commands, _colorImage, ImageLayout.TransferSrcOptimal, _readback, 1, &region);
        Check(_vk.EndCommandBuffer(_commands), "vkEndCommandBuffer");
        SubmitAndWait();

        void DrawLayer(Pipeline pipeline, Buffer buffer, int floats, ref float alpha)
        {
            if (floats == 0 || buffer.Handle == 0)
            {
                return;
            }

            _vk.CmdBindPipeline(_commands, PipelineBindPoint.Graphics, pipeline);
            ulong offset = 0;
            _vk.CmdBindVertexBuffers(_commands, 0, 1, &buffer, &offset);
            float value = alpha;
            _vk.CmdPushConstants(_commands, _pipelineLayout, ShaderStageFlags.FragmentBit, 0, sizeof(float), &value);
            _vk.CmdDraw(_commands, (uint)(floats / FloatsPerVertex), 1, 0, 0);
        }
    }

    private void EnsureReadback(ulong size)
    {
        if (_readback.Handle != 0 && _readbackSize >= size)
        {
            return;
        }

        if (_readback.Handle != 0)
        {
            _vk.DestroyBuffer(_device, _readback, null);
            _vk.FreeMemory(_device, _readbackMemory, null);
        }

        _readbackSize = size;
        // CACHED matters here: the CPU reads this buffer after every frame, and
        // reading uncached (write-combined) memory copies a 1280x960 frame in
        // 30 ms instead of 2 ms.
        _readback = CreateBuffer(size, BufferUsageFlags.TransferDstBit,
            MemoryPropertyFlags.HostVisibleBit | MemoryPropertyFlags.HostCoherentBit
            | MemoryPropertyFlags.HostCachedBit, out _readbackMemory);
    }

    private TextureImage ReadPixels(int width, int height)
    {
        var pixels = new byte[width * height * 4];
        void* pointer;
        Check(_vk.MapMemory(_device, _readbackMemory, 0, (ulong)pixels.Length, 0, &pointer), "vkMapMemory(readback)");
        try
        {
            Marshal.Copy((IntPtr)pointer, pixels, 0, pixels.Length);
        }
        finally
        {
            _vk.UnmapMemory(_device, _readbackMemory);
        }

        return new TextureImage(width, height, pixels);
    }

    private void SubmitAndWait()
    {
        CommandBuffer commands = _commands;
        var submit = new SubmitInfo
        {
            SType = StructureType.SubmitInfo,
            CommandBufferCount = 1,
            PCommandBuffers = &commands,
        };
        Check(_vk.QueueSubmit(_queue, 1, &submit, default), "vkQueueSubmit");
        Check(_vk.QueueWaitIdle(_queue), "vkQueueWaitIdle");
    }

    private static void Check(Result result, string what)
    {
        if (result != Result.Success)
        {
            throw new InvalidOperationException($"{what} failed: {result}");
        }
    }

    private static void Fill(byte[] pixels, (byte R, byte G, byte B) colour)
    {
        for (int i = 0; i < pixels.Length; i += 4)
        {
            pixels[i] = colour.R;
            pixels[i + 1] = colour.G;
            pixels[i + 2] = colour.B;
            pixels[i + 3] = 255;
        }
    }

    private void DestroyTarget()
    {
        if (!_targetReady)
        {
            return;
        }

        if (_opaquePipeline.Handle != 0)
        {
            _vk.DestroyPipeline(_device, _opaquePipeline, null);
            _opaquePipeline = default;
        }

        if (_alphaPipeline.Handle != 0)
        {
            _vk.DestroyPipeline(_device, _alphaPipeline, null);
            _alphaPipeline = default;
        }

        _vk.DestroyFramebuffer(_device, _framebuffer, null);
        _vk.DestroyImageView(_device, _colorView, null);
        _vk.DestroyImageView(_device, _depthView, null);
        _vk.DestroyImage(_device, _colorImage, null);
        _vk.DestroyImage(_device, _depthImage, null);
        _vk.FreeMemory(_device, _colorMemory, null);
        _vk.FreeMemory(_device, _depthMemory, null);
        _vk.DestroyRenderPass(_device, _renderPass, null);
        _targetReady = false;
        _pipelineReady = false;
    }

    public void Dispose()
    {
        if (_disposed || _device.Handle == 0)
        {
            _disposed = true;
            return;
        }

        _vk.DeviceWaitIdle(_device);
        DestroyTarget();

        if (_atlasView.Handle != 0)
        {
            _vk.DestroyImageView(_device, _atlasView, null);
            _vk.DestroyImage(_device, _atlasImage, null);
            _vk.FreeMemory(_device, _atlasMemory, null);
        }

        if (_sampler.Handle != 0)
        {
            _vk.DestroySampler(_device, _sampler, null);
        }

        if (_opaqueBuffer.Handle != 0)
        {
            _vk.DestroyBuffer(_device, _opaqueBuffer, null);
            _vk.FreeMemory(_device, _opaqueMemory, null);
        }

        if (_alphaBuffer.Handle != 0)
        {
            _vk.DestroyBuffer(_device, _alphaBuffer, null);
            _vk.FreeMemory(_device, _alphaMemory, null);
        }

        if (_readback.Handle != 0)
        {
            _vk.DestroyBuffer(_device, _readback, null);
            _vk.FreeMemory(_device, _readbackMemory, null);
        }

        if (_pipelineLayout.Handle != 0)
        {
            _vk.DestroyPipelineLayout(_device, _pipelineLayout, null);
        }

        if (_descriptorPool.Handle != 0)
        {
            _vk.DestroyDescriptorPool(_device, _descriptorPool, null);
        }

        if (_setLayout.Handle != 0)
        {
            _vk.DestroyDescriptorSetLayout(_device, _setLayout, null);
        }

        if (_commandPool.Handle != 0)
        {
            _vk.DestroyCommandPool(_device, _commandPool, null);
        }

        _vk.DestroyDevice(_device, null);
        _vk.DestroyInstance(_instance, null);
        _disposed = true;
    }
}
