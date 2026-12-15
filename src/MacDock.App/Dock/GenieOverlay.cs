using System.Diagnostics;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Media.Media3D;
using MacDock.Core.Dock;
using MacDock.Core.Native;

namespace MacDock.App.Dock;

/// <summary>Uma animação do gênio: imagem, janela e ícone em pixels físicos de tela.</summary>
internal sealed class GenieJob
{
    public required BitmapSource Image { get; init; }
    public required RECT WindowPx { get; init; }
    public required RECT IconPx { get; init; }
    /// <summary>false = minimizar (janela → ícone); true = restaurar (ícone → janela).</summary>
    public bool Reverse { get; init; }
    public double Duration { get; init; } = 0.4;
    /// <summary>O primeiro quadro já está na tela por cima da janela: pode minimizar.</summary>
    public Action? Covered { get; init; }
    /// <summary>Último quadro mostrado (no restaurar, a imagem cobre o lugar da janela): pode restaurar.</summary>
    public Action? Finished { get; init; }
    /// <summary>Fim de tudo (overlay já não mostra esta imagem). Recebe quadros e duração medida.</summary>
    public Action<int, double>? Done { get; init; }

    internal GeometryModel3D? Model;
    internal MeshGeometry3D? Mesh;
    internal int WaitTicks;
    internal double StartAt = -1;
    internal double RemoveAt = -1;
    internal bool FinishedCalled;
    internal int Frames;
}

/// <summary>
/// Janela por cima de tudo, transparente ao mouse e sem foco (WS_EX_TRANSPARENT | WS_EX_NOACTIVATE |
/// WS_EX_TOOLWINDOW), onde a imagem da janela escorre até o ícone numa malha (Viewport3D com câmera
/// ortográfica; 1 unidade = 1 DIP). Criada no primeiro uso e reaproveitada oculta: em ocioso não há
/// timer nem Rendering. Só ocupa o retângulo que cobre janela e ícone (menos pixels por quadro).
/// </summary>
internal sealed class GenieOverlay
{
    private const int Rows = 36;
    private const int Cols = 8;
    private const double RestoreHold = 0.12; // segura a imagem por cima enquanto a janela restaurada pinta

    private readonly Stopwatch _clock = Stopwatch.StartNew();
    private readonly List<GenieJob> _jobs = new();
    private readonly double[] _xy = new double[(Rows + 1) * (Cols + 1) * 2];
    private Window? _window;
    private Model3DGroup? _group;
    private OrthographicCamera? _camera;
    private IntPtr _hwnd;
    private RECT _boundsPx;
    private double _scale = 1;
    private bool _rendering;
    private int _idleTicks;
    private Int32Collection? _indices;
    private PointCollection? _uv;

    public bool IsBusy => _jobs.Count > 0;

    public void Play(GenieJob job)
    {
        EnsureWindow();
        RECT need = Union(Inflate(job.WindowPx, 4), Inflate(job.IconPx, 4));
        if (_jobs.Count > 0) need = Union(need, _boundsPx); // não encolhe com outra animação em curso
        need = Clip(need, VirtualScreen());
        if (need.Width <= 0 || need.Height <= 0)
        {
            job.Covered?.Invoke();
            job.Finished?.Invoke();
            job.Done?.Invoke(0, 0);
            return;
        }
        Place(need);

        var brush = new ImageBrush(job.Image) { ViewportUnits = BrushMappingMode.Absolute, Viewport = new Rect(0, 0, 1, 1), Stretch = Stretch.Fill };
        RenderOptions.SetBitmapScalingMode(brush, BitmapScalingMode.Linear);
        brush.Freeze();
        var material = new DiffuseMaterial(brush);
        material.Freeze();
        job.Mesh = new MeshGeometry3D { TriangleIndices = Indices(), TextureCoordinates = TextureCoords() };
        job.Model = new GeometryModel3D(job.Mesh, material) { BackMaterial = material };
        UpdateMesh(job, job.Reverse ? 1 : 0);
        _group!.Children.Add(job.Model);
        _jobs.Add(job);

        if (!_window!.IsVisible)
        {
            _window.Show(); // ShowActivated=false + WS_EX_NOACTIVATE: não rouba o foco
            Place(need);    // Show pode reposicionar pelo Left/Top do WPF
        }
        StartRendering();
    }

    /// <summary>Encerra tudo na hora (desligar a opção, sair).</summary>
    public void CancelAll()
    {
        foreach (var j in _jobs.ToList())
        {
            if (!j.FinishedCalled) Safe(j.Covered);
            FinishJob(j);
            RemoveJob(j);
        }
        Hide();
    }

    public void Close()
    {
        CancelAll();
        _window?.Close();
        _window = null;
    }

    private void EnsureWindow()
    {
        if (_window != null) return;
        _camera = new OrthographicCamera { LookDirection = new Vector3D(0, 0, -1), UpDirection = new Vector3D(0, 1, 0), NearPlaneDistance = 0.1, FarPlaneDistance = 100 };
        _group = new Model3DGroup();
        _group.Children.Add(new AmbientLight(Colors.White));
        var viewport = new Viewport3D { Camera = _camera, IsHitTestVisible = false, ClipToBounds = true };
        viewport.Children.Add(new ModelVisual3D { Content = _group });
        RenderOptions.SetEdgeMode(viewport, EdgeMode.Unspecified);

        _window = new Window
        {
            Title = "MacDock Gênio",
            WindowStyle = WindowStyle.None,
            AllowsTransparency = true,
            Background = Brushes.Transparent,
            Topmost = true,
            ShowInTaskbar = false,
            ShowActivated = false,
            Focusable = false,
            ResizeMode = ResizeMode.NoResize,
            IsHitTestVisible = false,
            Content = viewport,
            Width = 1,
            Height = 1,
        };
        _hwnd = new WindowInteropHelper(_window).EnsureHandle();
        User32.AddExStyle(_hwnd, User32.WS_EX_TRANSPARENT | User32.WS_EX_NOACTIVATE | User32.WS_EX_TOOLWINDOW | User32.WS_EX_LAYERED);
    }

    private void Place(RECT px)
    {
        _boundsPx = px;
        const uint flags = User32.SWP_NOACTIVATE;
        User32.SetWindowPos(_hwnd, new IntPtr(-1), px.Left, px.Top, px.Width, px.Height, flags);
        double scale = VisualTreeHelper.GetDpi(_window!).DpiScaleX;
        if (Math.Abs(scale - _scale) > 0.001)
        {
            // A troca de DPI (WM_DPICHANGED) pode ter redimensionado a janela: aplica de novo.
            _scale = scale;
            User32.SetWindowPos(_hwnd, new IntPtr(-1), px.Left, px.Top, px.Width, px.Height, flags);
        }
        double w = px.Width / _scale, h = px.Height / _scale;
        _window!.Width = w;
        _window.Height = h;
        if (_window.Content is FrameworkElement fe)
        {
            fe.Width = w;
            fe.Height = h;
        }
        _camera!.Width = w;
        _camera.Position = new Point3D(w / 2, -h / 2, 10);
    }

    private void StartRendering()
    {
        _idleTicks = 0;
        if (_rendering) return;
        _rendering = true;
        CompositionTarget.Rendering += OnRendering;
    }

    private void OnRendering(object? sender, EventArgs e)
    {
        double now = _clock.Elapsed.TotalSeconds;
        foreach (var job in _jobs.ToList())
        {
            if (job.StartAt < 0)
            {
                // Espera o 1º quadro aparecer (o render depois do 1º tick) antes de liberar o minimizar.
                if (++job.WaitTicks < 2) continue;
                job.StartAt = now;
                Safe(job.Covered);
            }
            double t = Math.Clamp((now - job.StartAt) / job.Duration, 0, 1);
            double eased = GenieMesh.Ease(t);
            UpdateMesh(job, job.Reverse ? 1 - eased : eased);
            job.Frames++;
            if (t >= 1 && !job.FinishedCalled)
            {
                FinishJob(job);
                job.RemoveAt = now + (job.Reverse ? RestoreHold : 0);
            }
            if (job.FinishedCalled && now >= job.RemoveAt) RemoveJob(job);
        }

        if (_jobs.Count == 0)
        {
            // Um quadro vazio antes de esconder: a próxima exibição não mostra imagem velha.
            if (++_idleTicks >= 2) Hide();
        }
    }

    private void FinishJob(GenieJob job)
    {
        if (job.FinishedCalled) return;
        job.FinishedCalled = true;
        Safe(job.Finished);
    }

    private void RemoveJob(GenieJob job)
    {
        if (!_jobs.Remove(job)) return;
        if (job.Model != null) _group?.Children.Remove(job.Model);
        double measured = job.StartAt >= 0 ? _clock.Elapsed.TotalSeconds - job.StartAt : 0;
        try
        {
            job.Done?.Invoke(job.Frames, measured);
        }
        catch (Exception ex)
        {
            Log.Write("Gênio: erro no fim da animação: " + ex.Message);
        }
    }

    private void Hide()
    {
        if (_rendering)
        {
            _rendering = false;
            CompositionTarget.Rendering -= OnRendering;
        }
        if (_window != null && _jobs.Count == 0) _window.Hide();
    }

    private void UpdateMesh(GenieJob job, double progress)
    {
        double s = _scale;
        var win = new GenieRect((job.WindowPx.Left - _boundsPx.Left) / s, (job.WindowPx.Top - _boundsPx.Top) / s, job.WindowPx.Width / s, job.WindowPx.Height / s);
        var icon = new GenieRect((job.IconPx.Left - _boundsPx.Left) / s, (job.IconPx.Top - _boundsPx.Top) / s, job.IconPx.Width / s, job.IconPx.Height / s);
        GenieMesh.Compute(win, icon, progress, Rows, Cols, _xy);
        var pts = new Point3DCollection((Rows + 1) * (Cols + 1));
        for (int i = 0; i < _xy.Length; i += 2) pts.Add(new Point3D(_xy[i], -_xy[i + 1], 0));
        pts.Freeze();
        job.Mesh!.Positions = pts;
    }

    private Int32Collection Indices()
    {
        if (_indices != null) return _indices;
        var idx = new Int32Collection(Rows * Cols * 6);
        for (int r = 0; r < Rows; r++)
        {
            for (int c = 0; c < Cols; c++)
            {
                int a = r * (Cols + 1) + c, b = a + 1, d = a + Cols + 1, e = d + 1;
                // Sentido anti-horário visto da câmera (y para cima no 3D).
                idx.Add(a); idx.Add(d); idx.Add(b);
                idx.Add(b); idx.Add(d); idx.Add(e);
            }
        }
        idx.Freeze();
        return _indices = idx;
    }

    private PointCollection TextureCoords()
    {
        if (_uv != null) return _uv;
        var uv = new PointCollection((Rows + 1) * (Cols + 1));
        for (int r = 0; r <= Rows; r++)
            for (int c = 0; c <= Cols; c++)
                uv.Add(new Point((double)c / Cols, (double)r / Rows));
        uv.Freeze();
        return _uv = uv;
    }

    private static void Safe(Action? a)
    {
        try
        {
            a?.Invoke();
        }
        catch (Exception ex)
        {
            Log.Write("Gênio: erro na ação da janela: " + ex.Message);
        }
    }

    private static RECT VirtualScreen()
    {
        int x = GetSystemMetrics(76), y = GetSystemMetrics(77), w = GetSystemMetrics(78), h = GetSystemMetrics(79);
        return new RECT { Left = x, Top = y, Right = x + w, Bottom = y + h };
    }

    [System.Runtime.InteropServices.DllImport("user32.dll")]
    private static extern int GetSystemMetrics(int index);

    private static RECT Inflate(RECT r, int d) => new() { Left = r.Left - d, Top = r.Top - d, Right = r.Right + d, Bottom = r.Bottom + d };

    private static RECT Union(RECT a, RECT b) => new()
    {
        Left = Math.Min(a.Left, b.Left),
        Top = Math.Min(a.Top, b.Top),
        Right = Math.Max(a.Right, b.Right),
        Bottom = Math.Max(a.Bottom, b.Bottom),
    };

    private static RECT Clip(RECT a, RECT b) => new()
    {
        Left = Math.Max(a.Left, b.Left),
        Top = Math.Max(a.Top, b.Top),
        Right = Math.Min(a.Right, b.Right),
        Bottom = Math.Min(a.Bottom, b.Bottom),
    };
}
