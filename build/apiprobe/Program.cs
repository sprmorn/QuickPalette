using System;
using System.Runtime.InteropServices;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Media;
using Windows.UI.Composition;

class CompositionBackdropSmoke
{
    [ComImport, Guid("29E691FA-4567-4DCA-B319-D0F207EBE8AB"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    public interface ICompositorInterop
    {
        IntPtr CreateCompositionTargetForHwnd(IntPtr hwnd, [MarshalAs(UnmanagedType.Bool)] bool isTopmost);
    }

    [ComImport, Guid("A1BEA8BA-D726-4663-8129-6B5E7927FFA6"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    public interface ICompositionTargetInterop
    {
        void SetRoot(IntPtr visual);
    }

    [STAThread]
    static void Main()
    {
        var app = new Application();
        app.Startup += async (_, _) =>
        {
            try
            {
                var win = new Window
                {
                    Width = 600,
                    Height = 400,
                    WindowStyle = WindowStyle.None,
                    AllowsTransparency = false, // Composition 目标不能挂 layered 窗口
                    Background = Brushes.Transparent,
                    Topmost = true,
                };
                win.Show();
                var hwnd = new WindowInteropHelper(win).Handle;

                // ① Compositor + interop
                Console.WriteLine("STEP1: new Compositor");
                var compositor = new Compositor();
                Console.WriteLine("STEP2: As<ICompositorInterop>");
                var interop = WinRT.CastExtensions.As<ICompositorInterop>(compositor);
                Console.WriteLine("STEP3: CreateCompositionTargetForHwnd");
                var targetPtr = interop.CreateCompositionTargetForHwnd(hwnd, false);
                Console.WriteLine("STEP4: GetObjectForIUnknown");
                var targetInterop = (ICompositionTargetInterop)Marshal.GetObjectForIUnknown(targetPtr);
                Marshal.Release(targetPtr);

                // ② 圆角形状 + BackdropBrush（桌面模糊，Pane 真身）
                var shape = compositor.CreateSpriteShape();
                var geom = compositor.CreateRoundedRectangleGeometry();
                geom.Size = new System.Numerics.Vector2(600, 400);
                geom.CornerRadius = new System.Numerics.Vector2(24, 24);
                shape.Geometry = geom;
                shape.FillBrush = compositor.CreateBackdropBrush();

                var sv = compositor.CreateShapeVisual();
                sv.Size = new System.Numerics.Vector2(600, 400);
                sv.Shapes.Add(shape);

                // ③ tint 层：圆角 + 主题色 39%
                var tintShape = compositor.CreateSpriteShape();
                var tintGeom = compositor.CreateRoundedRectangleGeometry();
                tintGeom.Size = new System.Numerics.Vector2(600, 400);
                tintGeom.CornerRadius = new System.Numerics.Vector2(24, 24);
                tintShape.Geometry = tintGeom;
                tintShape.FillBrush = compositor.CreateColorBrush(Windows.UI.Color.FromArgb(100, 43, 52, 70));
                var svTint = compositor.CreateShapeVisual();
                svTint.Size = new System.Numerics.Vector2(600, 400);
                svTint.Shapes.Add(tintShape);

                var root = compositor.CreateContainerVisual();
                root.Children.InsertAtBottom(sv);
                root.Children.InsertAtTop(svTint);

                var visualPtr = WinRT.MarshalInterface<Windows.UI.Composition.Visual>.FromManaged(root);
                targetInterop.SetRoot(visualPtr);
                WinRT.MarshalInterface<Windows.UI.Composition.Visual>.DisposeAbi(visualPtr);

                Console.WriteLine("[✓] Composition backdrop attached");
                await Task.Delay(6000);
                app.Shutdown();
            }
            catch (Exception ex)
            {
                Console.WriteLine("[✗] " + ex);
                app.Shutdown();
            }
        };
        app.Run();
    }
}
