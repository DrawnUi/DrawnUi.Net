using System.Numerics;
using System.Reflection;
using OpenTK.Windowing.Common;
using OpenTK.Windowing.Desktop;
using Xunit;

namespace DrawnUi.Add3d;

[CollectionDefinition("Post GL", DisableParallelization = true)]
public class PostGlCollection { }

[Collection("Post GL")]
public unsafe class PostChainTests
{
    [Fact]
    public void Live_slots_do_not_alias()
    {
        PostPass3D P(string name) => new(name, "source");
        var c = new PostChain3D(P("a"), P("b"), P("c"), P("d"), new("finish","source", Input:"a"));
        Assert.Equal(new[] {0,1,2,1}, c.Slots);
        Assert.Equal(0,c.Inputs[4]);
        Assert.Throws<ArgumentException>(() => new PostChain3D(P("x"),P("x")));
        Assert.Throws<ArgumentException>(() => new PostChain3D(new PostPass3D("x","s",Input:"x")));
        Assert.Throws<ArgumentException>(() => new PostChain3D(new PostPass3D("out","s",2)));
    }

    [Fact]
    public void Named_tap_depth_and_focus_on_gpu()
    {
        GLFWProvider.CheckForMainThread = false;
        using var window = new NativeWindow(new NativeWindowSettings {
            StartVisible=false, StartFocused=false, ClientSize=new(64,64),
            API=ContextAPI.OpenGL, APIVersion=new Version(3,3), Profile=ContextProfile.Core });
        window.MakeCurrent();
        var renderer = new Renderer3D();
        var target = new RenderTarget();
        const BindingFlags flags = BindingFlags.NonPublic | BindingFlags.Static | BindingFlags.Instance;
        object Call(string name, params object[] args) => typeof(Renderer3D).GetMethod(name,flags)!.Invoke(renderer,args);
        static T Field<T>(object obj, string name) => (T)obj.GetType().GetField(name)!.GetValue(obj);
        var post = Call("EnsurePost",target,true,false,false,false,64,64,true,false);
        Assert.NotNull(post);
        var output = Call("HalfFloatLevel",64,64);
        var inputs = new ShaderInputs {Size = new Vector2(64,64)};
        inputs.Uniforms.Add(("uRed",new[]{.25f}));
        var src = new float[64*64*4];
        for (int i=0;i<4096;i++) { src[i*4]=i%2; src[i*4+3]=1; }
        Gl.glBindTexture(0x0DE1,Field<uint>(post,"Color"));
        fixed(float* ptr=src) Gl.glTexSubImage2D(0x0DE1,0,0,0,64,64,0x1908,0x1406,ptr);
        var depth = new float[4096*2];
        for (int i=0;i<4096;i++) depth[2*i]=.5f;
        Gl.glBindTexture(0x0DE1,Field<uint>(post,"Second"));
        fixed(float* ptr=depth) Gl.glTexSubImage2D(0x0DE1,0,0,0,64,64,0x8227,0x1406,ptr);
        Gl.glBindTexture(0x0DE1,0);
        float[] Run(PostChain3D chain, DepthOfField? lens)
        {
            Call("PostPasses",post,chain,lens,inputs,null,null,null,0f,Matrix4x4.Identity,null,
                (ToneMapping)0,1f,Field<uint>(output,"Frame"),false);
            var px=new float[4];
            Gl.glBindFramebuffer(0x8D40, Field<uint>(output,"Frame"));
            fixed(float* ptr=px) Gl.glReadPixels(32,32,1,1,0x1908,0x1406,ptr);
            Gl.glBindFramebuffer(0x8D40,0);
            return px;
        }
        var chain=new PostChain3D(
            new("red","uniform float uRed;\nhalf4 post(float2 uv, half4 color) { return half4(uRed,0.0,0.0,1.0); }"),
            new("green","uniform float2 iResolution;\nhalf4 post(float2 uv, half4 color) { return half4(0.0,iResolution.x/64.0,0.0,1.0); }",2),
            new("mix","half4 post(float2 uv, half4 color) { return half4(dui_input(uv).r,dui_previous(uv).g,dui_depth(uv),1.0); }",Input:"red"));
        var result=Run(chain,null);
        Assert.InRange(result[0],.51f,.55f);
        Assert.InRange(result[1],.71f,.75f);
        Assert.InRange(result[2],.98f,1.01f);
        var images=Field<Array>(post,"Extra");
        Run(chain,null);
        Assert.Same(images,Field<Array>(post,"Extra"));
        var sharp=Run(null,new DepthOfField(1,0,1,.2f));
        var soft=Run(null,new DepthOfField(5,0,1,.2f));
        Assert.Empty(Field<Array>(post,"Extra"));
        Assert.True(soft[0]>sharp[0]+.1f,$"focused={sharp[0]} blurred={soft[0]}");
        Call("FreeLevel",output);
        Call("FreePost",target);
    }
}
