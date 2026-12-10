using System;
using System.Buffers.Binary;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Effects;
using System.Windows.Media.Imaging;

namespace XsgApp;

/// <summary>
/// XSG_SHADER=1 (iOS: SIMCTL_CHILD_XSG_SHADER=1; Android: adb shell setprop debug.mono.env XSG_SHADER=1; desktop: the
/// window's content): five SteelBlue tiles under ShaderEffects with registered WGSL replacements, since ProGPU runs no DX9
/// bytecode. The first three show their second sampler (s1), a VisualBrush of a gradient rectangle, an ImageBrush of a
/// checkerboard and a VisualBrush of a TextBlock: the paths where ProGPU.Wpf records a sampler brush into a texture. The
/// fourth draws constant red and the fifth passes its input through, so it shows the tile itself.
/// XSG_SHADER=nested: a line of text drawn directly, by a VisualBrush whose visual has no effect or one of several effects, and
/// by a VisualBrush that is itself an effect's sampler ("in a sampler"). All must be equally sharp.
/// </summary>
internal static class ShaderProbe
{
    public static void Show(Window owner)
    {
#if IOS
        // A managed exception in the frame callback becomes an NSException without its text; log it first.
        ObjCRuntime.Runtime.MarshalManagedException += (_, e) => Console.WriteLine("[Xsg] managed exception: " + e.Exception);
#endif
        new Window { Title = "ShaderEffect", Owner = owner, Width = 340, SizeToContent = SizeToContent.Height, Content = CreateContent() }.Show();
    }

    /// <summary>The probe's content; the desktop head shows it as its window's content.</summary>
    public static FrameworkElement CreateContent() =>
        Environment.GetEnvironmentVariable("XSG_SHADER") == "nested" ? CreateNestedPanel() : CreatePanel();

    private static FrameworkElement CreateNestedPanel()
    {
        RegisterShaders();
        var panel = new StackPanel { Margin = new Thickness(20) };
        panel.Children.Add(new TextBlock { Text = "Effects in a VisualBrush", FontSize = 20, FontWeight = FontWeights.SemiBold, Margin = new Thickness(0, 0, 0, 12) });
        panel.Children.Add(TextTile("Direct"));
        panel.Children.Add(Brushed("No effect", null));
        panel.Children.Add(Brushed("Pass-through", new PassEffect()));
        panel.Children.Add(Brushed("Text sampler", new SecondSamplerEffect { Second = new VisualBrush(TextTile("Text sampler")) }));
        panel.Children.Add(Sampled("Effect in a sampler", new PassEffect()));
        panel.Children.Add(Sampled("Sampler in a sampler", new SecondSamplerEffect { Second = new VisualBrush(TextTile("Sampler in a sampler")) }));
        panel.Children.Add(Sampled("Shadow in a sampler", new DropShadowEffect { BlurRadius = 2, ShadowDepth = 2, Opacity = 0.4 }));
        panel.Children.Add(Brushed("Blur 0.1", new BlurEffect { Radius = 0.1 }));
        panel.Children.Add(Brushed("Drop shadow", new DropShadowEffect { BlurRadius = 2, ShadowDepth = 2, Opacity = 0.4 }));
        return panel;
    }

    // Under an effect that draws its sampler: a VisualBrush of the line, which has the given effect of its own.
    private static FrameworkElement Sampled(string label, Effect effect)
    {
        var content = TextTile(label);
        content.Effect = effect;
        var tile = TextTile("");
        tile.Effect = new SecondSamplerEffect { Second = new VisualBrush(content) };
        return tile;
    }

    private static FrameworkElement Brushed(string label, Effect? effect)
    {
        var tile = TextTile(label);
        tile.Effect = effect;
        return new System.Windows.Shapes.Rectangle { Width = TileWidth, Height = TileHeight, Margin = tile.Margin, Fill = new VisualBrush(tile) { Stretch = Stretch.None } };
    }

    private const double TileWidth = 260, TileHeight = 36;

    private static Border TextTile(string label) => new()
    {
        Width = TileWidth, Height = TileHeight, Margin = new Thickness(0, 0, 0, 8), Background = Brushes.White,
        Child = new TextBlock { Text = label + ": sharp text", Foreground = Brushes.Black, FontSize = 16, VerticalAlignment = VerticalAlignment.Center },
    };

    private static void RegisterShaders()
    {
        // ProGPU runs no DX9 bytecode: a ShaderEffect renders only through a registered WGSL replacement.
        System.Windows.Media.ProGPU.Composition.Mil.WpfShaderEffectRegistry.Register(typeof(SecondSamplerEffect).FullName!,
            "fn wpf_effect_main(uv: vec2<f32>, inputColor: vec4<f32>) -> vec4<f32> { return wpf_sample_register(1u, uv); }");
        System.Windows.Media.ProGPU.Composition.Mil.WpfShaderEffectRegistry.Register(typeof(RedEffect).FullName!,
            "fn wpf_effect_main(uv: vec2<f32>, inputColor: vec4<f32>) -> vec4<f32> { return vec4<f32>(1.0, 0.0, 0.0, 1.0); }");
        System.Windows.Media.ProGPU.Composition.Mil.WpfShaderEffectRegistry.Register(typeof(PassEffect).FullName!,
            "fn wpf_effect_main(uv: vec2<f32>, inputColor: vec4<f32>) -> vec4<f32> { return inputColor; }");
    }

    private static FrameworkElement CreatePanel()
    {
        RegisterShaders();
        var panel = new StackPanel { Margin = new Thickness(20) };
        panel.Children.Add(new TextBlock { Text = "ShaderEffect samplers", FontSize = 20, FontWeight = FontWeights.SemiBold, Margin = new Thickness(0, 0, 0, 12) });
        panel.Children.Add(Tile("Visual sampler", new VisualBrush(new System.Windows.Shapes.Rectangle { Width = 64, Height = 32, Fill = new LinearGradientBrush(Colors.OrangeRed, Colors.Gold, 0) })));
        panel.Children.Add(Tile("Bitmap sampler", new ImageBrush(Checkerboard())));
        panel.Children.Add(Tile("Text sampler", new VisualBrush(new TextBlock { Text = "Text in a VisualBrush", Foreground = Brushes.Black, Background = Brushes.White, Padding = new Thickness(4) })));
        panel.Children.Add(Tile("Red (no sampler)", null, new RedEffect()));
        panel.Children.Add(Tile("Pass-through", null, new PassEffect()));
        return panel;
    }

    private static FrameworkElement Tile(string label, Brush? sampler, Effect? effect = null)
    {
        var tile = new Border
        {
            Height = 50,
            Margin = new Thickness(0, 0, 0, 8),
            Background = Brushes.SteelBlue,
            Child = new TextBlock { Text = label, Foreground = Brushes.White, Margin = new Thickness(8) },
            Effect = effect ?? new SecondSamplerEffect { Second = sampler! },
        };
        return new StackPanel { Children = { new TextBlock { Text = label }, tile } };
    }

    // A 16x16 two-colour checkerboard of 4x4 cells.
    private static BitmapSource Checkerboard()
    {
        var pixels = new uint[16 * 16];
        for (int y = 0; y < 16; y++)
            for (int x = 0; x < 16; x++)
                pixels[y * 16 + x] = ((x / 4 + y / 4) & 1) == 0 ? 0xFF2E8B57u : 0xFFF5F5F5u;
        return BitmapSource.Create(16, 16, 96, 96, PixelFormats.Bgra32, null, pixels, 16 * 4);
    }

    private sealed class RedEffect : OneInputEffect { }
    private sealed class PassEffect : OneInputEffect { }

    private abstract class OneInputEffect : ShaderEffect
    {
        public static readonly DependencyProperty InputProperty = RegisterPixelShaderSamplerProperty("Input", typeof(OneInputEffect), 0);

        protected OneInputEffect()
        {
            var shader = new PixelShader();
            shader.SetStreamSource(new MemoryStream(SecondSamplerEffect.Program()));
            PixelShader = shader;
            UpdateShaderValue(InputProperty);
        }
    }

    private sealed class SecondSamplerEffect : ShaderEffect
    {
        public static readonly DependencyProperty InputProperty = RegisterPixelShaderSamplerProperty("Input", typeof(SecondSamplerEffect), 0);
        public static readonly DependencyProperty SecondProperty = RegisterPixelShaderSamplerProperty("Second", typeof(SecondSamplerEffect), 1);

        public SecondSamplerEffect()
        {
            var shader = new PixelShader();
            shader.SetStreamSource(new MemoryStream(Program()));
            PixelShader = shader;
            UpdateShaderValue(InputProperty);
            UpdateShaderValue(SecondProperty);
        }

        public Brush Input { get => (Brush)GetValue(InputProperty); set => SetValue(InputProperty, value); }
        public Brush Second { get => (Brush)GetValue(SecondProperty); set => SetValue(SecondProperty, value); }

        // ps_2_0: dcl t0.xy; dcl_2d s0; dcl_2d s1; texld r0, t0, s1; mov oC0, r0; end.
        internal static byte[] Program()
        {
            uint[] words = [0xffff0200,
                0x0200001f, 0x80000000, 0xb0030000,
                0x0200001f, 0x90000000, 0xa00f0800,
                0x0200001f, 0x90000000, 0xa00f0801,
                0x03000042, 0x800f0000, 0xb0e40000, 0xa0e40801,
                0x02000001, 0x800f0800, 0x80e40000,
                0x0000ffff];
            var bytes = new byte[words.Length * 4];
            for (int i = 0; i < words.Length; i++) BinaryPrimitives.WriteUInt32LittleEndian(bytes.AsSpan(i * 4), words[i]);
            return bytes;
        }
    }
}
