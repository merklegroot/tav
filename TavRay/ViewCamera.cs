using System.Numerics;
using Raylib_cs;

namespace TavRay;

/// <summary>Pixel-host zoom for the room picture. Wheel zooms toward the cursor. Ctrl+0 restores the settled view.</summary>
public class ViewCamera
{
    private const float MinZoom = 0.5f;
    private const float MaxZoom = 8f;
    private const float WheelStep = 1.15f;

    public static ViewCamera? Current { get; set; }

    private Camera2D _camera = new()
    {
        Zoom = 1f,
    };

    private bool _panning;
    private Vector2 _panLast;
    private bool _drawingPictures;

    public Camera2D Camera => _camera;

    public static Vector2 ScreenMouse()
    {
        if (Current is ViewCamera view)
            return view.MouseWorld();

        return Raylib.GetMousePosition();
    }

    public bool Active => MathF.Abs(_camera.Zoom - 1f) > 0.001f
        || MathF.Abs(_camera.Target.X) > 0.01f
        || MathF.Abs(_camera.Target.Y) > 0.01f;

    public Vector2 MouseWorld()
    {
        Vector2 mouse = Raylib.GetMousePosition();
        if (!Active)
            return mouse;

        return Raylib.GetScreenToWorld2D(mouse, _camera);
    }

    public void Update()
    {
        if (!Raylib.IsWindowReady())
            return;

        bool ctrl = Raylib.IsKeyDown(KeyboardKey.KEY_LEFT_CONTROL) ||
                    Raylib.IsKeyDown(KeyboardKey.KEY_RIGHT_CONTROL) ||
                    Raylib.IsKeyDown(KeyboardKey.KEY_LEFT_SUPER) ||
                    Raylib.IsKeyDown(KeyboardKey.KEY_RIGHT_SUPER);

        float wheel = Raylib.GetMouseWheelMove();
        if (wheel > 0f)
            ZoomTowardMouse(WheelStep);
        else if (wheel < 0f)
            ZoomTowardMouse(1f / WheelStep);

        if (ctrl && (Raylib.IsKeyPressed(KeyboardKey.KEY_EQUAL) || Raylib.IsKeyPressed(KeyboardKey.KEY_KP_ADD)))
            ZoomTowardCenter(WheelStep);
        if (ctrl && (Raylib.IsKeyPressed(KeyboardKey.KEY_MINUS) || Raylib.IsKeyPressed(KeyboardKey.KEY_KP_SUBTRACT)))
            ZoomTowardCenter(1f / WheelStep);
        if (ctrl && Raylib.IsKeyPressed(KeyboardKey.KEY_ZERO))
            ResetView();

        UpdatePan();
        if (!Active)
            ResetView();
    }

    /// <summary>Return the picture to the settled zoom and pan.</summary>
    public void ResetView()
    {
        Reset();
    }

    public void Begin()
    {
        if (!Active)
            return;

        _drawingPictures = true;
        Raylib.BeginMode2D(_camera);
    }

    public void End()
    {
        if (!_drawingPictures)
            return;

        Raylib.EndMode2D();
        _drawingPictures = false;
    }

    /// <summary>Texture passes reset the projection, so the picture camera has to be put back.</summary>
    public void Reapply()
    {
        if (_drawingPictures && Active)
            Raylib.BeginMode2D(_camera);
    }

    private void ZoomTowardMouse(float factor) => ZoomAt(Raylib.GetMousePosition(), factor);

    private void ZoomTowardCenter(float factor)
    {
        var center = new Vector2(Raylib.GetScreenWidth() * 0.5f, Raylib.GetScreenHeight() * 0.5f);
        ZoomAt(center, factor);
    }

    private void ZoomAt(Vector2 screen, float factor)
    {
        Vector2 before = Active ? Raylib.GetScreenToWorld2D(screen, _camera) : screen;
        _camera.Zoom = Math.Clamp(_camera.Zoom * factor, MinZoom, MaxZoom);
        Vector2 after = Raylib.GetScreenToWorld2D(screen, _camera);
        _camera.Target.X += before.X - after.X;
        _camera.Target.Y += before.Y - after.Y;
    }

    private void UpdatePan()
    {
        bool ctrl = Raylib.IsKeyDown(KeyboardKey.KEY_LEFT_CONTROL) ||
                    Raylib.IsKeyDown(KeyboardKey.KEY_RIGHT_CONTROL) ||
                    Raylib.IsKeyDown(KeyboardKey.KEY_LEFT_SUPER) ||
                    Raylib.IsKeyDown(KeyboardKey.KEY_RIGHT_SUPER);
        bool down = Raylib.IsMouseButtonDown(MouseButton.MOUSE_BUTTON_MIDDLE) ||
                    (ctrl && Raylib.IsMouseButtonDown(MouseButton.MOUSE_BUTTON_RIGHT));
        Vector2 mouse = Raylib.GetMousePosition();
        if (!down)
        {
            _panning = false;
            return;
        }

        if (!_panning)
        {
            _panning = true;
            _panLast = mouse;
            return;
        }

        Vector2 delta = mouse - _panLast;
        _panLast = mouse;
        float zoom = MathF.Max(0.001f, _camera.Zoom);
        _camera.Target.X -= delta.X / zoom;
        _camera.Target.Y -= delta.Y / zoom;
    }

    private void Reset()
    {
        _camera.Zoom = 1f;
        _camera.Target = Vector2.Zero;
        _camera.Offset = Vector2.Zero;
        _panning = false;
    }
}
