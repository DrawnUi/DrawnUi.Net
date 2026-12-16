namespace DrawnUi.OpenTk;

/// <summary>The GPU backend a <see cref="DrawnUiWindow"/> draws with (same names as DrawnUI for Rust).</summary>
public enum GpuBackend
{
    /// <summary>ANGLE on Windows when it works there, otherwise desktop OpenGL.</summary>
    Auto,

    /// <summary>ANGLE: OpenGL ES 3 on Direct3D 11 (Windows).</summary>
    Angle,

    /// <summary>The desktop OpenGL driver.</summary>
    OpenGL,
}
