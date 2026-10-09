using System;
using System.Collections.Generic;
using Avalonia;
using Avalonia.Input;
using Avalonia.OpenGL;
using Avalonia.OpenGL.Controls;
using AnimeStudio.GUI.Core.Preview;
using OpenTK.Graphics.OpenGL;

namespace AnimeStudio.GUI.Avalonia.Controls
{
    using MeshRenderer = AnimeStudio.GUI.Core.Preview.MeshRenderer;

    // the GL context is only current in the render callbacks, changes wait for the next frame
    public sealed class MeshView : OpenGlControlBase, global::Avalonia.Rendering.ICustomHitTest
    {
        public static readonly StyledProperty<MeshData> MeshProperty = AvaloniaProperty.Register<MeshView, MeshData>(nameof(Mesh));

        private readonly MeshRenderer renderer = new();
        private readonly Queue<Action<MeshRenderer>> pending = new();
        private bool meshChanged = true;
        private bool ready;
        private Point last;
        private bool rotating, panning;

        public event Action<string> GlVersionReported;

        public MeshView()
        {
            Focusable = true;
        }

        public bool HitTest(Point point) => true;

        public MeshData Mesh
        {
            get => GetValue(MeshProperty);
            set => SetValue(MeshProperty, value);
        }

        protected override void OnPropertyChanged(AvaloniaPropertyChangedEventArgs change)
        {
            base.OnPropertyChanged(change);
            if (change.Property == MeshProperty)
            {
                meshChanged = true;
                RequestNextFrameRendering();
            }
        }

        public void Run(Action<MeshRenderer> action)
        {
            pending.Enqueue(action);
            RequestNextFrameRendering();
        }

        protected override void OnOpenGlInit(GlInterface gl)
        {
            GL.LoadBindings(new BindingsContext(gl));
            var isEs = GlVersion.Type == GlProfileType.OpenGLES;
            renderer.Initialize(isEs ? MeshRenderer.EsHeader : MeshRenderer.DesktopHeader);
            ready = true;
            meshChanged = true;
            GlVersionReported?.Invoke(GL.GetString(StringName.Version));
        }

        protected override void OnOpenGlDeinit(GlInterface gl)
        {
            renderer.Dispose();
            ready = false;
        }

        protected override void OnOpenGlRender(GlInterface gl, int fb)
        {
            if (!ready)
                return;
            if (meshChanged)
            {
                meshChanged = false;
                renderer.SetMesh(Mesh);
            }
            while (pending.Count > 0)
                pending.Dequeue()(renderer);

            var scaling = global::Avalonia.Controls.TopLevel.GetTopLevel(this)?.RenderScaling ?? 1;
            renderer.Resize((int)(Bounds.Width * scaling), (int)(Bounds.Height * scaling));
            renderer.Render();
        }

        protected override void OnPointerPressed(PointerPressedEventArgs e)
        {
            base.OnPointerPressed(e);
            var point = e.GetCurrentPoint(this);
            last = point.Position;
            rotating = point.Properties.IsLeftButtonPressed;
            panning = point.Properties.IsRightButtonPressed;
            e.Pointer.Capture(this);
            Focus();
        }

        protected override void OnPointerMoved(PointerEventArgs e)
        {
            base.OnPointerMoved(e);
            if (!rotating && !panning)
                return;
            var position = e.GetPosition(this);
            var dx = (float)(last.X - position.X);
            var dy = (float)(last.Y - position.Y);
            last = position;
            Run(r =>
            {
                if (rotating)
                    r.Rotate(dx, dy);
                if (panning)
                    r.Pan(dx, dy);
            });
        }

        protected override void OnPointerReleased(PointerReleasedEventArgs e)
        {
            base.OnPointerReleased(e);
            rotating = panning = false;
            e.Pointer.Capture(null);
        }

        protected override void OnPointerWheelChanged(PointerWheelEventArgs e)
        {
            base.OnPointerWheelChanged(e);
            var delta = (float)(e.Delta.Y * 120);
            Run(r => r.Zoom(delta));
            e.Handled = true;
        }

        private sealed class BindingsContext : OpenTK.IBindingsContext
        {
            private readonly GlInterface gl;
            public BindingsContext(GlInterface gl) => this.gl = gl;
            public IntPtr GetProcAddress(string procName) => gl.GetProcAddress(procName);
        }
    }
}
