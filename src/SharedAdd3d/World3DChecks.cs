#nullable enable
using System.Numerics;

namespace DrawnUi.Add3d;

/// <summary>The user's device failed World3D (driver, GPU memory, a shader that does not build), not the app's scene.</summary>
internal sealed class World3DDeviceException(string message, Exception? cause = null) : InvalidOperationException(message, cause);

/// <summary>What the native frame refuses as a mistake of the app, told here with its cause.</summary>
internal static class World3DChecks
{
    /// <summary>Called for every frame, before the native call.</summary>
    public static void Camera(in Camera3D camera, float seconds)
    {
        if (!Finite(camera.Position) || !Finite(camera.LookAt))
            throw new InvalidOperationException($"World3D camera: Position {camera.Position} and LookAt {camera.LookAt} must be finite numbers.");

        if (!(camera.FovDeg > 0 && camera.FovDeg < 180))
            throw new InvalidOperationException($"World3D camera: FovDeg {camera.FovDeg} must be above 0 and below 180.");

        if (!(camera.Near > 0 && camera.Far > camera.Near && float.IsFinite(camera.Far)))
            throw new InvalidOperationException($"World3D camera: Near {camera.Near} must be above 0 and Far {camera.Far} above Near.");

        var view = camera.Position - camera.LookAt;
        if (view.X * view.X + view.Z * view.Z < 1e-12f)
            throw new InvalidOperationException("World3D camera: it looks straight up or down, or Position equals LookAt. Move one of them a little sideways.");

        if (!float.IsFinite(seconds))
            throw new InvalidOperationException($"World3D time: {seconds} seconds is not a finite number.");
    }

    /// <summary>Called only after a frame failed: the native side reads the matrices of every frame already.</summary>
    public static void Transforms(ReadOnlySpan<Matrix4x4> transforms)
    {
        for (var i = 0; i < transforms.Length; i++)
        {
            for (var row = 0; row < 4; row++)
            {
                for (var column = 0; column < 4; column++)
                {
                    if (!float.IsFinite(transforms[i][row, column]))
                        throw new InvalidOperationException($"World3D transform {i} has a value that is not a finite number (row {row + 1}, column {column + 1}).");
                }
            }
        }
    }

    private static bool Finite(Vector3 v) => float.IsFinite(v.X) && float.IsFinite(v.Y) && float.IsFinite(v.Z);
}
