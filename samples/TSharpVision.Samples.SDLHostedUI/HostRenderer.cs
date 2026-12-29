using System.Runtime.InteropServices;
using SDL3;

namespace TSharpVision.Samples.SDLHostedUI;

/// <summary>
/// The host's own graphics: a moving pattern over the whole window, computed from the simulation's tick, and any texture
/// laid over it with an opacity. Its own shaders, pipelines and render pass; it has no idea what the texture shows.
/// </summary>
internal sealed unsafe class HostRenderer : IDisposable
{
    private readonly IntPtr _device;
    private readonly SDL.GPUTextureFormat _format;
    private IntPtr _scene, _overlay, _nearest, _linear;

    public HostRenderer(IntPtr device, SDL.GPUTextureFormat format)
    {
        (_device, _format) = (device, format);
        try
        {
            _scene = Pipeline("SceneFrag", samplers: 0, blend: false);
            _overlay = Pipeline("OverlayFrag", samplers: 1, blend: true);
            _nearest = Sampler(SDL.GPUFilter.Nearest);
            _linear = Sampler(SDL.GPUFilter.Linear);
        }
        catch
        {
            Dispose();
            throw;
        }
    }

    /// <summary>Records one frame. <paramref name="picture"/> zero: the scene alone.</summary>
    public void Draw(IntPtr commands, IntPtr target, uint width, uint height, float time, float state,
        IntPtr picture, SDL.GPUViewport at, bool exact, float opacity)
    {
        SDL.GPUColorTargetInfo color = new() { Texture = target, LoadOp = SDL.GPULoadOp.DontCare, StoreOp = SDL.GPUStoreOp.Store };
        IntPtr pass = SDL.BeginGPURenderPass(commands, (IntPtr)(&color), 1, IntPtr.Zero);
        if (pass == IntPtr.Zero) throw new InvalidOperationException(SDL.GetError());
        float* values = stackalloc float[4] { time, width / (float)Math.Max(1, height), state, 0 };
        SDL.PushGPUFragmentUniformData(commands, 0, (IntPtr)values, 16);
        SDL.BindGPUGraphicsPipeline(pass, _scene);
        SDL.DrawGPUPrimitives(pass, 3, 1, 0, 0);
        if (picture != IntPtr.Zero)
        {
            values[0] = opacity;
            SDL.PushGPUFragmentUniformData(commands, 0, (IntPtr)values, 16);
            SDL.SetGPUViewport(pass, in at);
            SDL.Rect clip = new() { X = (int)at.X, Y = (int)at.Y, W = (int)at.W, H = (int)at.H };
            SDL.SetGPUScissor(pass, in clip); // the triangle is larger than its viewport
            SDL.BindGPUGraphicsPipeline(pass, _overlay);
            SDL.GPUTextureSamplerBinding binding = new() { Texture = picture, Sampler = exact ? _nearest : _linear };
            SDL.BindGPUFragmentSamplers(pass, 0, (IntPtr)(&binding), 1);
            SDL.DrawGPUPrimitives(pass, 3, 1, 0, 0);
        }
        SDL.EndGPURenderPass(pass);
    }

    private IntPtr Sampler(SDL.GPUFilter filter)
    {
        IntPtr sampler = SDL.CreateGPUSampler(_device, new SDL.GPUSamplerCreateInfo
        {
            MinFilter = filter, MagFilter = filter,
            AddressModeU = SDL.GPUSamplerAddressMode.ClampToEdge, AddressModeV = SDL.GPUSamplerAddressMode.ClampToEdge,
        });
        return sampler != IntPtr.Zero ? sampler : throw new InvalidOperationException(SDL.GetError());
    }

    private IntPtr Pipeline(string fragment, uint samplers, bool blend)
    {
        IntPtr vs = IntPtr.Zero, ps = IntPtr.Zero;
        try
        {
            vs = Shader("HostVert", ShaderCross.ShaderStage.Vertex, 0, 0);
            ps = Shader(fragment, ShaderCross.ShaderStage.Fragment, samplers, 1);
            var target = new SDL.GPUColorTargetDescription { Format = _format };
            if (blend)
            {
                target.BlendState = new SDL.GPUColorTargetBlendState
                {
                    SrcColorBlendFactor = SDL.GPUBlendFactor.SrcAlpha, DstColorBlendFactor = SDL.GPUBlendFactor.OneMinusSrcAlpha,
                    SrcAlphaBlendFactor = SDL.GPUBlendFactor.One, DstAlphaBlendFactor = SDL.GPUBlendFactor.OneMinusSrcAlpha,
                    ColorBlendOp = SDL.GPUBlendOp.Add, AlphaBlendOp = SDL.GPUBlendOp.Add,
                };
                ((byte*)&target.BlendState)[25] = 1; // enable_blend: SDL3-CS 3.4.10.2 has no setter for it
            }
            var info = new SDL.GPUGraphicsPipelineCreateInfo
            {
                VertexShader = vs, FragmentShader = ps, PrimitiveType = SDL.GPUPrimitiveType.TriangleList,
                TargetInfo = new SDL.GPUGraphicsPipelineTargetInfo { ColorTargetDescriptions = (IntPtr)(&target), NumColorTargets = 1 },
            };
            IntPtr pipeline = SDL.CreateGPUGraphicsPipeline(_device, in info);
            return pipeline != IntPtr.Zero ? pipeline : throw new InvalidOperationException(SDL.GetError());
        }
        finally
        {
            if (vs != IntPtr.Zero) SDL.ReleaseGPUShader(_device, vs);
            if (ps != IntPtr.Zero) SDL.ReleaseGPUShader(_device, ps);
        }
    }

    // SPIR-V made ahead of time: the shader library of Linux and macOS has no HLSL compiler.
    private IntPtr Shader(string name, ShaderCross.ShaderStage stage, uint samplers, uint uniforms)
    {
        using Stream resource = typeof(HostRenderer).Assembly.GetManifestResourceStream(name + ".spv")
            ?? throw new InvalidOperationException($"host shader: the resource {name}.spv is missing");
        var code = new byte[resource.Length];
        resource.ReadExactly(code);
        fixed (byte* bytes = code)
        {
            var spirv = new ShaderCross.SPIRVInfo { ByteCode = (IntPtr)bytes, ByteCodeSize = (UIntPtr)code.Length, ManagedEntrypoint = "main", ShaderStage = stage };
            var resources = new ShaderCross.GraphicsShaderResourceInfo { NumSamplers = samplers, NumUniformBuffers = uniforms };
            IntPtr shader = ShaderCross.CompileGraphicsShaderFromSPIRV(_device, ref spirv, ref resources, 0);
            return shader != IntPtr.Zero ? shader : throw new InvalidOperationException($"host shader: {SDL.GetError()}");
        }
    }

    public void Dispose()
    {
        if (_scene != IntPtr.Zero) SDL.ReleaseGPUGraphicsPipeline(_device, _scene);
        if (_overlay != IntPtr.Zero) SDL.ReleaseGPUGraphicsPipeline(_device, _overlay);
        if (_nearest != IntPtr.Zero) SDL.ReleaseGPUSampler(_device, _nearest);
        if (_linear != IntPtr.Zero) SDL.ReleaseGPUSampler(_device, _linear);
        _scene = _overlay = _nearest = _linear = IntPtr.Zero;
    }
}
