#nullable disable
#if !(IOS || MACCATALYST)
using System.Numerics;
using static DrawnUi.Add3d.Programs3D;

namespace DrawnUi.Add3d;

internal sealed unsafe partial class Renderer3D
{
    sealed class Stage
    {
        public Program3D Program;
        public int Scene, Previous, Input, Depth, Ba, Inverse, Lens, On, Gather;
        public Stage(Program3D p)
        {
            Program = p;
            int L(string name) => Location(p.Id, name);
            Scene = L("u_scene");
            Previous = L("u_previous");
            Input = L("u_input");
            Depth = L("u_dof_depth");
            Ba = L("u_dof_ba");
            Inverse = L("u_dof_inverse");
            Lens = L("u_dof");
            On = L("u_dof_on");
            Gather = L("u_dofed");
        }
    }

    // Context-local LRU. Failed sources also stay cached to avoid repeated compilation.
    readonly List<(string Source, bool Intermediate, Stage Stage)> _postStages = new();
    Stage _gather, _focused;
    uint _lastLocations;

    Stage CompilePost(string source, bool intermediate, string builtIn = null)
    {
        for (int i = 0; builtIn == null && i < _postStages.Count; i++)
        {
            var entry = _postStages[i];
            if (entry.Source != source || entry.Intermediate != intermediate) continue;
            _postStages.RemoveAt(i);
            _postStages.Add(entry);
            return entry.Stage;
        }
        var p = new Program3D { Decls = new List<Decl>() };
        string fs = builtIn;
        if (fs == null)
        {
            var code = Shaders3D.LibraryCode(source, p.Decls);
            var defines = intermediate ? "#define DUI_INTERMEDIATE\n#define DUI_POST" : "#define DUI_POST";
            fs = PostChainFs.Replace("//DUI_POST_BEGIN", defines)
                .Replace("//DUI_POST\n", SkslPrelude + "\n" + Shaders3D.GlslDeclarations(p.Decls) + "\n" + code + "\n");
        }
        p.Id = Link(PostVs, fs, out p.Vs, out p.Fs);
        Finish(p);
        Gl.glDeleteShader(p.Vs);
        Gl.glDeleteShader(p.Fs);
        Stage stage = null;
        if (p.Error == null) stage = new Stage(p);
        else Gl.glDeleteProgram(p.Id);
        if (builtIn != null) return stage;
        if (_postStages.Count >= 32)
        {
            if (_postStages[0].Stage is { } old)
            {
                if (_lastLocations == old.Program.Id) _lastLocations = 0;
                Gl.glDeleteProgram(old.Program.Id);
            }
            _postStages.RemoveAt(0);
        }
        _postStages.Add((source, intermediate, stage));
        return stage;
    }

    static void BindPost(uint unit, uint texture)
    {
        Gl.glActiveTexture(TEXTURE0 + unit);
        Gl.glBindTexture(TEXTURE_2D, texture);
    }

    static void Route(Post3D p, PostChain3D chain, bool lens)
    {
        if (lens && p.Gather.Frame == 0)
            p.Gather = HalfFloatLevel(Math.Max(1,p.W/2), Math.Max(1,p.H/2));
        if (!lens && p.Gather.Frame != 0)
        {
            FreeLevel(p.Gather);
            p.Gather = default;
        }
        if (ReferenceEquals(chain,p.Route)) return;
        var scales = chain?.Scales ?? Array.Empty<int>();
        if (!scales.AsSpan().SequenceEqual(p.Route?.Scales ?? Array.Empty<int>()))
        {
            foreach (var image in p.Extra) FreeLevel(image);
            p.Extra = new Level[scales.Length];
            for (int i = 0; i < scales.Length; i++)
                p.Extra[i] = HalfFloatLevel(Math.Max(1,p.W/scales[i]), Math.Max(1,p.H/scales[i]));
        }
        p.Route = chain;
    }

    Stage RunPost(Post3D p, PostChain3D chain, DepthOfField? lens, ShaderInputs shaders, Matrix4x4 inverse)
    {
        Route(p, chain, lens.HasValue);
        if (chain == null && !lens.HasValue) return null;
        uint previous = p.Color;
        BindPost(0,p.Color);
        BindPost(7,p.Second);
        void Start(Stage stage, int width, int height, uint input)
        {
            var program = stage.Program;
            Gl.glUseProgram(program.Id);
            SlotInputs(program, shaders, new Vector2(width,height), 0);
            Gl.glUniform2f(program.Resolution,width,height);
            BindPost(8,previous);
            BindPost(9,input);
            Gl.glUniform1i(stage.Scene,0);
            Gl.glUniform1i(stage.Depth,7);
            Gl.glUniform1i(stage.Previous,8);
            Gl.glUniform1i(stage.Input,9);
            Gl.glUniform1i(stage.Ba,p.Motion ? 1 : 0);
            var matrix = inverse;
            Gl.glUniformMatrix4fv(stage.Inverse,1,0,(float*)&matrix);
            if (lens is { } d)
            {
                var values = Vector4.Max(Vector4.Zero, new Vector4(d.FocusDistance,d.FocusRange,d.Aperture,d.MaxBlur));
                Gl.glUniform4fv(stage.Lens,1,(float*)&values);
            }
        }
        static void Draw(Level level)
        {
            Gl.glBindFramebuffer(FRAMEBUFFER, level.Frame);
            Gl.glViewport(0,0,level.W,level.H);
            Gl.glDrawArrays(TRIANGLES,0,3);
        }
        if (lens.HasValue)
        {
            _gather ??= CompilePost(null,false,PostDofFs);
            if (_gather == null) return null;
            Start(_gather,p.Gather.W,p.Gather.H,p.Color);
            Draw(p.Gather);
        }
        Stage final = null;
        uint tap = p.Color;
        if (chain != null)
        {
            for (var i = 0; i < chain.Passes.Length; i++)
            {
                var intermediate = i < chain.Slots.Length;
                var stage = CompilePost(chain.Passes[i].Shader, intermediate);
                if (stage == null) break;
                tap = chain.Inputs[i] < 0 ? p.Color : p.Extra[chain.Inputs[i]].Texture;
                if (!intermediate) { final = stage; break; }
                var target = p.Extra[chain.Slots[i]];
                Start(stage,target.W,target.H,tap);
                Draw(target);
                previous = target.Texture;
            }
        }
        if (final == null && lens.HasValue) final = _focused ??= CompilePost(null,false,PostChainFs);
        if (final != null)
        {
            Start(final,p.W,p.H,tap);
            BindPost(6,p.Gather.Texture);
            Gl.glUniform1i(final.Gather,6);
            Gl.glUniform1i(final.On,lens.HasValue ? 1 : 0);
        }
        return final;
    }
}
#endif
