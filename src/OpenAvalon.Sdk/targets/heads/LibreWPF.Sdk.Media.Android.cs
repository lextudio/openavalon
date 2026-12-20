// Sounds and videos on Android, compiled with the Android entry point (LibreWPF.Sdk.Entry.Android.cs), which registers the
// service: MediaPlayer, MediaElement, SoundPlayerAction and VideoDrawing play local files with Android's MediaPlayer. It is
// source in the app because ProGPU.Wpf, which has the players of the other systems, is not built against the Android SDK.
#nullable enable
using System;
using System.Windows.Media.ProGPU.Platform;
using Android.Graphics;
using Android.Media;
using Android.Opengl;
using ProGPU.Wpf.Interop;
using AndroidPlayer = Android.Media.MediaPlayer;

namespace LibreWPF.Hosting;

internal sealed class LibreWpfAndroidMediaService : IPortableAudioPlaybackService
{
    private static readonly LibreWpfAndroidMediaService s_default = new();

    internal static void EnsureRegistered() => PortableWpfServiceRegistry.EnsureAudioPlayback(s_default);

    public IPortableAudioPlayback Open(string path)
    {
        ArgumentException.ThrowIfNullOrEmpty(path);
        if (!System.IO.File.Exists(path)) throw new System.IO.FileNotFoundException(null, path);
        return Open(player => player.SetDataSource(path));
    }

    public IPortableAudioPlayback Open(ReadOnlySpan<byte> data)
    {
        var source = new ByteSource(data.ToArray());
        return Open(player => player.SetDataSource(source));
    }

    private static Playback Open(Action<AndroidPlayer> setSource)
    {
        var player = new AndroidPlayer();
        try
        {
            using (var builder = new AudioAttributes.Builder())
            {
                using AudioAttributes attributes = builder.SetUsage(AudioUsageKind.Media)!.SetContentType(AudioContentType.Music)!.Build()!;
                player.SetAudioAttributes(attributes);
            }
            setSource(player);
            player.Prepare(); // a local file: this only reads its headers
            bool hasAudio = false, hasVideo = false;
            foreach (AndroidPlayer.TrackInfo track in player.GetTrackInfo() ?? [])
            {
                hasAudio |= track.TrackType == MediaTrackType.Audio;
                hasVideo |= track.TrackType == MediaTrackType.Video;
            }
            return hasVideo && player.VideoWidth > 0 && player.VideoHeight > 0
                ? new VideoPlayback(player, hasAudio)
                : new Playback(player);
        }
        catch (Java.Lang.Exception e)
        {
            player.Release();
            throw new System.IO.InvalidDataException("Android cannot play this media. " + e.Message, e);
        }
        catch
        {
            player.Release();
            throw;
        }
    }

    private class Playback : IPortableAudioPlayback
    {
        private AndroidPlayer? _player;
        private bool _isStarted, _hasFailed;
        private double _volume = 1, _balance, _speed = 1, _appliedSpeed = 1;

        internal Playback(AndroidPlayer player)
        {
            _player = player;
            Duration = TimeSpan.FromMilliseconds(Math.Max(0, player.Duration));
            player.Error += (_, e) =>
            {
                _hasFailed = true;
                e.Handled = true;
            };
        }

        protected AndroidPlayer Player => _player ?? throw new ObjectDisposedException(nameof(LibreWpfAndroidMediaService));

        protected bool IsDisposed => _player == null;

        public TimeSpan Duration { get; }

        public TimeSpan Position
        {
            get => TimeSpan.FromMilliseconds(Math.Clamp(Player.CurrentPosition, 0, Duration.TotalMilliseconds));
            set => Player.SeekTo((long)Math.Clamp(value.TotalMilliseconds, 0, Duration.TotalMilliseconds), MediaPlayerSeekMode.Closest);
        }

        public bool IsPlaying => !_hasFailed && Player.IsPlaying;

        public double Volume
        {
            set
            {
                _volume = value;
                ApplyVolume();
            }
        }

        public double Balance
        {
            set
            {
                _balance = value;
                ApplyVolume();
            }
        }

        public double SpeedRatio
        {
            set
            {
                _speed = Math.Clamp(value, 0.1, 8);
                if (IsPlaying) ApplySpeed();
            }
        }

        public void Play()
        {
            if (_hasFailed) throw new InvalidOperationException("Android stopped playing this media.");
            Player.Start();
            _isStarted = true;
            ApplySpeed();
        }

        public void Pause()
        {
            // It is an error for a player that was never started.
            if (_isStarted && !_hasFailed) Player.Pause();
        }

        public virtual void Dispose()
        {
            AndroidPlayer? player = _player;
            _player = null;
            player?.Release();
            player?.Dispose();
        }

        private void ApplyVolume() =>
            Player.SetVolume((float)(_volume * Math.Min(1, 1 - _balance)), (float)(_volume * Math.Min(1, 1 + _balance)));

        // Only while it plays: setting a speed starts a paused player.
        private void ApplySpeed()
        {
            if (_speed == _appliedSpeed) return;
            try
            {
                using var parameters = new PlaybackParams();
                Player.PlaybackParams = parameters.SetSpeed((float)_speed)!;
            }
            catch (Java.Lang.RuntimeException)
            {
                // This device does not support the speed for this media: the old one stays.
            }
            _appliedSpeed = _speed;
        }
    }

    private sealed class VideoPlayback : Playback, IPortableVideoPlayback
    {
        private readonly VideoFrameTexture _frame = new();
        private readonly FrameReader _reader;

        internal VideoPlayback(AndroidPlayer player, bool hasAudio) : base(player)
        {
            HasAudio = hasAudio;
            // Android reports the upright size, with square pixels.
            (NaturalWidth, NaturalHeight) = (player.VideoWidth, player.VideoHeight);
            _reader = new FrameReader(NaturalWidth, NaturalHeight);
            try
            {
                using var surface = new Android.Views.Surface(_reader.Texture);
                player.SetSurface(surface);
                surface.Release(); // the player has its own reference
            }
            catch
            {
                _reader.Dispose();
                throw;
            }
        }

        public bool HasAudio { get; }

        public int NaturalWidth { get; }

        public int NaturalHeight { get; }

        public bool UpdateFrame() => !IsDisposed && _reader.Read(_frame);

        public bool TryGetPortableMediaPlayerFrame(out PortableMediaPlayerFrame frame)
        {
            frame = new PortableMediaPlayerFrame(_frame.Width, _frame.Height, _frame.Version, _frame);
            return !IsDisposed && _frame.Version != 0;
        }

        public override void Dispose()
        {
            if (IsDisposed) return;
            base.Dispose();
            _reader.Dispose();
            _frame.Dispose();
        }
    }

    /// <summary>
    /// Copies the pictures a decoder sends to a SurfaceTexture. Decoders deliver pixel formats of their own, which only OpenGL ES can
    /// read on every device; it also applies the rotation and the crop of the video.
    /// </summary>
    private sealed class FrameReader : IDisposable
    {
        private const string VertexShader = """
            attribute vec2 position;
            uniform mat4 transform;
            varying vec2 coordinate;
            void main() {
                coordinate = (transform * vec4(position, 0.0, 1.0)).xy;
                gl_Position = vec4(position.x * 2.0 - 1.0, 1.0 - position.y * 2.0, 0.0, 1.0);
            }
            """;

        // Pixels are read from the bottom up and as RGBA: the picture is drawn upside down, with red and blue exchanged.
        private const string FragmentShader = """
            #extension GL_OES_EGL_image_external : require
            precision mediump float;
            uniform samplerExternalOES picture;
            varying vec2 coordinate;
            void main() {
                gl_FragColor = vec4(texture2D(picture, coordinate).bgr, 1.0);
            }
            """;

        private readonly int _width, _height;
        private readonly EGLDisplay _display;
        private readonly EGLContext _context;
        private readonly EGLSurface _target;
        private readonly int _program, _transform, _texture;
        private readonly float[] _matrix = new float[16];
        private readonly Java.Nio.ByteBuffer _pixels;
        private volatile bool _hasPicture;

        internal FrameReader(int width, int height)
        {
            (_width, _height) = (width, height);
            _display = EGL14.EglGetDisplay(EGL14.EglDefaultDisplay)!;
            var version = new int[2];
            Check(EGL14.EglInitialize(_display, version, 0, version, 1));
            var configs = new EGLConfig[1];
            var count = new int[1];
            Check(EGL14.EglChooseConfig(_display,
                [EGL14.EglRedSize, 8, EGL14.EglGreenSize, 8, EGL14.EglBlueSize, 8, EGL14.EglAlphaSize, 8,
                 EGL14.EglSurfaceType, EGL14.EglPbufferBit, EGL14.EglRenderableType, EGL14.EglOpenglEs2Bit, EGL14.EglNone],
                0, configs, 0, 1, count, 0) && count[0] > 0);
            _context = EGL14.EglCreateContext(_display, configs[0], EGL14.EglNoContext, [EGL14.EglContextClientVersion, 2, EGL14.EglNone], 0)!;
            Check(!EGL14.EglNoContext!.Equals(_context));
            _target = EGL14.EglCreatePbufferSurface(_display, configs[0], [EGL14.EglWidth, width, EGL14.EglHeight, height, EGL14.EglNone], 0)!;
            if (EGL14.EglNoSurface!.Equals(_target) || !EGL14.EglMakeCurrent(_display, _target, _target, _context))
            {
                EGL14.EglDestroyContext(_display, _context);
                Check(false);
            }
            try
            {
                _program = GLES20.GlCreateProgram();
                GLES20.GlAttachShader(_program, Compile(GLES20.GlVertexShader, VertexShader));
                GLES20.GlAttachShader(_program, Compile(GLES20.GlFragmentShader, FragmentShader));
                GLES20.GlBindAttribLocation(_program, 0, "position");
                GLES20.GlLinkProgram(_program);
                _transform = GLES20.GlGetUniformLocation(_program, "transform");
                var names = new int[1];
                GLES20.GlGenTextures(1, names, 0);
                _texture = names[0];
                GLES20.GlBindTexture(GLES11Ext.GlTextureExternalOes, _texture);
                foreach (int filter in new[] { GLES20.GlTextureMinFilter, GLES20.GlTextureMagFilter })
                    GLES20.GlTexParameteri(GLES11Ext.GlTextureExternalOes, filter, GLES20.GlLinear);
                foreach (int wrap in new[] { GLES20.GlTextureWrapS, GLES20.GlTextureWrapT })
                    GLES20.GlTexParameteri(GLES11Ext.GlTextureExternalOes, wrap, GLES20.GlClampToEdge);
                using (Java.Nio.ByteBuffer bytes = Java.Nio.ByteBuffer.AllocateDirect(8 * sizeof(float))!)
                {
                    // It is copied into a buffer object, so it need not outlive this block.
                    using Java.Nio.FloatBuffer corners = bytes.Order(Java.Nio.ByteOrder.NativeOrder()!)!.AsFloatBuffer()!;
                    corners.Put([0, 0, 1, 0, 0, 1, 1, 1]);
                    corners.Position(0);
                    GLES20.GlGenBuffers(1, names, 0);
                    GLES20.GlBindBuffer(GLES20.GlArrayBuffer, names[0]);
                    GLES20.GlBufferData(GLES20.GlArrayBuffer, 8 * sizeof(float), corners, GLES20.GlStaticDraw);
                }
                GLES20.GlEnableVertexAttribArray(0);
                GLES20.GlVertexAttribPointer(0, 2, GLES20.GlFloat, false, 0, 0);
                GLES20.GlUseProgram(_program);
                GLES20.GlViewport(0, 0, width, height);
                int error = GLES20.GlGetError();
                if (error != GLES20.GlNoError) throw new InvalidOperationException($"OpenGL ES cannot show this video (0x{error:X}).");
            }
            catch
            {
                Release();
                throw;
            }
            Leave();
            _pixels = Java.Nio.ByteBuffer.AllocateDirect(checked(width * height * 4))!;
            Texture = new SurfaceTexture(_texture);
            Texture.FrameAvailable += (_, _) => _hasPicture = true;
        }

        internal SurfaceTexture Texture { get; }

        internal bool Read(VideoFrameTexture frame)
        {
            if (!_hasPicture) return false;
            _hasPicture = false;
            if (!EGL14.EglMakeCurrent(_display, _target, _target, _context)) return false;
            try
            {
                Texture.UpdateTexImage();
                Texture.GetTransformMatrix(_matrix);
                GLES20.GlUniformMatrix4fv(_transform, 1, false, _matrix, 0);
                GLES20.GlDrawArrays(GLES20.GlTriangleStrip, 0, 4);
                _pixels.Position(0);
                GLES20.GlReadPixels(0, 0, _width, _height, GLES20.GlRgba, GLES20.GlUnsignedByte, _pixels);
                if (GLES20.GlGetError() != GLES20.GlNoError) return false;
                frame.Update(_pixels.GetDirectBufferAddress(), _width, _height, _width * 4);
                return true;
            }
            finally
            {
                Leave();
            }
        }

        public void Dispose()
        {
            Texture.Release();
            Texture.Dispose();
            Release();
            _pixels.Dispose();
        }

        // The context takes its texture, program and buffer with it.
        private void Release()
        {
            Leave();
            EGL14.EglDestroySurface(_display, _target);
            EGL14.EglDestroyContext(_display, _context);
        }

        private void Leave() => EGL14.EglMakeCurrent(_display, EGL14.EglNoSurface, EGL14.EglNoSurface, EGL14.EglNoContext);

        private static int Compile(int type, string source)
        {
            int shader = GLES20.GlCreateShader(type);
            GLES20.GlShaderSource(shader, source);
            GLES20.GlCompileShader(shader);
            return shader;
        }

        private static void Check(bool success)
        {
            if (!success) throw new InvalidOperationException($"OpenGL ES is not available (0x{EGL14.EglGetError():X}).");
        }
    }

    private sealed class ByteSource(byte[] data) : MediaDataSource
    {
        public override long Size => data.Length;

        public override int ReadAt(long position, byte[]? buffer, int offset, int size)
        {
            if (position >= data.Length) return -1;
            int count = (int)Math.Min(size, data.Length - position);
            Array.Copy(data, position, buffer!, offset, count);
            return count;
        }

        public override void Close() { }
    }
}
