using System;
using Raylib_cs;

namespace LJTrainer.Core
{
    /// <summary>
    /// High-performance shader and DWM transparent framebuffer blend pipeline.
    /// Keeps normal windows 100% opaque while allowing true per-pixel alpha in Mini Overlay mode.
    /// </summary>
    public static class ShaderFxManager
    {
        private static Shader _overlayAlphaShader;
        private static bool _overlayShaderLoaded = false;

        // OpenGL blend constants
        private const int GL_ZERO = 0;
        private const int GL_ONE = 1;
        private const int GL_SRC_ALPHA = 0x0302;
        private const int GL_ONE_MINUS_SRC_ALPHA = 0x0303;
        private const int GL_FUNC_ADD = 0x8006;

        // Unpremultiplied output; BeginOverlayBlend() performs exact single premultiplication for DWM
        private const string OverlayAlphaFragmentCode = @"#version 330
in vec2 fragTexCoord;
in vec4 fragColor;
out vec4 finalColor;
uniform sampler2D texture0;
void main()
{
    vec4 texel = texture(texture0, fragTexCoord);
    float a = texel.a * fragColor.a;
    if (a < 0.01) discard;
    finalColor = vec4(fragColor.rgb, a);
}
";

        public static void Initialize(int width, int height)
        {
            try
            {
                _overlayAlphaShader = Raylib.LoadShaderFromMemory(null, OverlayAlphaFragmentCode);
                _overlayShaderLoaded = _overlayAlphaShader.Id > 0;
            }
            catch
            {
                _overlayShaderLoaded = false;
            }
        }

        /// <summary>
        /// Keeps the normal window 100% opaque (alpha channel locked at 255 from ClearBackground)
        /// even when TransparentWindow is enabled for Mini Overlay mode.
        /// </summary>
        public static void BeginOpaqueWindowBlend()
        {
            Rlgl.SetBlendFactorsSeparate(
                GL_SRC_ALPHA, GL_ONE_MINUS_SRC_ALPHA,
                GL_ZERO, GL_ONE,
                GL_FUNC_ADD, GL_FUNC_ADD);
            Raylib.BeginBlendMode(BlendMode.CustomSeparate);
        }

        public static void EndOpaqueWindowBlend()
        {
            Raylib.EndBlendMode();
        }

        /// <summary>
        /// Activates exact DWM-compatible separate alpha blending so anti-aliased lines, circles,
        /// and text composite cleanly over a transparent framebuffer with zero black edges or dark fringes.
        /// </summary>
        public static void BeginOverlayBlend()
        {
            Rlgl.SetBlendFactorsSeparate(
                GL_SRC_ALPHA, GL_ONE_MINUS_SRC_ALPHA,
                GL_ONE, GL_ONE_MINUS_SRC_ALPHA,
                GL_FUNC_ADD, GL_FUNC_ADD);
            Raylib.BeginBlendMode(BlendMode.CustomSeparate);
        }

        public static void EndOverlayBlend()
        {
            Raylib.EndBlendMode();
        }

        public static void BeginOverlayAlphaMode()
        {
            if (_overlayShaderLoaded)
            {
                Raylib.BeginShaderMode(_overlayAlphaShader);
            }
        }

        public static void EndOverlayAlphaMode()
        {
            if (_overlayShaderLoaded)
            {
                Raylib.EndShaderMode();
            }
        }

        public static void ResizeBuffer(int width, int height)
        {
            if (width <= 0 || height <= 0) return;
        }

        public static void Cleanup()
        {
            if (_overlayShaderLoaded)
            {
                try
                {
                    Raylib.UnloadShader(_overlayAlphaShader);
                }
                catch { }
                _overlayShaderLoaded = false;
            }
        }
    }
}
