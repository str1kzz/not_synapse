using System;
using System.Drawing;
using System.Drawing.Drawing2D;

namespace BarracudaOverlay
{
    internal static class DeviceLinkVisuals
    {
        internal const int AnimationMs = 2000;
        private const float LinkCenterY = 16.5f;
        private static readonly Color Lost = Color.FromArgb(255, 121, 127);
        private static readonly Color Restored = BatteryOverlay.HealthyCharge;

        internal static void Draw(Graphics graphics, GraphicsPath icon, Rectangle bounds, bool disconnected, float progress,
            DisconnectAnimation disconnectAnimation, RestoreAnimation restoreAnimation)
        {
            GraphicsState row = graphics.Save();
            graphics.SetClip(Rectangle.Inflate(bounds, -2, -1), CombineMode.Intersect);
            graphics.TranslateTransform(bounds.Left, bounds.Top + (bounds.Height - 34) / 2f);
            if (disconnected)
                DrawLost(graphics, icon, bounds.Width, progress, disconnectAnimation);
            else
                DrawRestored(graphics, icon, bounds.Width, progress, restoreAnimation);
            graphics.Restore(row);
        }

        private static void DrawLost(Graphics graphics, GraphicsPath icon, int overlayWidth, float progress, DisconnectAnimation animation)
        {
            Color glow = Color.FromArgb(92, 244, 72, 88);
            float center = overlayWidth / 2f;
            float glowWidth = overlayWidth + 4f;
            float offset = 0f;
            float firstWave = 1f;
            float secondWave = 1f;
            if (progress < 1f)
            {
                if (animation == DisconnectAnimation.DoublePulse)
                {
                    firstWave = Math.Min(1f, progress / 0.32f);
                    secondWave = Math.Max(0f, Math.Min(1f, (progress - 0.34f) / 0.40f));
                    glow = Color.FromArgb(glow.A + (int)(78 * WaveStrength(firstWave) + 60 * WaveStrength(secondWave)), glow);
                }
                else
                {
                    float settle = Math.Min(1f, progress / 0.52f);
                    offset = -8f * (1f - settle) * (1f - settle) * (float)Math.Sin(4 * Math.PI * settle);
                    glowWidth *= 0.58f + 0.42f * Math.Min(1f, progress / 0.82f);
                    glow = Color.FromArgb(glow.A + (int)(76 * WaveStrength(Math.Min(1f, progress / 0.64f))), glow);
                }
            }

            DrawGlow(graphics, center, glowWidth, glow);
            DrawWave(graphics, center, firstWave, Lost, 150);
            DrawWave(graphics, center, secondWave, Lost, 115);
            DrawLinkGlyph(graphics, icon, Lost, center + offset);
        }

        private static void DrawRestored(Graphics graphics, GraphicsPath icon, int overlayWidth, float progress, RestoreAnimation animation)
        {
            float center = overlayWidth / 2f;
            float fullGlowWidth = overlayWidth + 4f;
            Color glow = Color.FromArgb(79, 46, 213, 121);
            if (animation == RestoreAnimation.RunningOutline)
            {
                float glowProgress = SmoothStep(Math.Min(1f, progress / 0.70f));
                DrawGlow(graphics, center, fullGlowWidth * (0.55f + 0.45f * glowProgress),
                    Color.FromArgb((int)(glow.A * (0.13f + 0.87f * glowProgress)), glow));
                float reveal = Math.Min(1f, progress / 0.58f);
                if (reveal < 1f)
                {
                    DrawLinkGlyph(graphics, icon, Color.FromArgb(51, Restored), center);
                    GraphicsState clip = graphics.Save();
                    graphics.SetClip(new RectangleF(center - 13, 1, 26 * reveal, 33), CombineMode.Intersect);
                    DrawLinkGlyph(graphics, icon, Restored, center);
                    graphics.Restore(clip);
                }
                else
                    DrawLinkGlyph(graphics, icon, Restored, center);
                return;
            }

            float glowBrightness = 0.18f + 0.82f * SmoothStep(Math.Min(1f, progress / 0.34f));
            float glowSize = 0.82f + 0.18f * SmoothStep(Math.Min(1f, progress / 0.70f));
            DrawGlow(graphics, center, fullGlowWidth * glowSize, Color.FromArgb((int)(glow.A * glowBrightness), glow));
            float ring = Math.Max(0f, Math.Min(1f, (progress - 0.14f) / 0.63f));
            DrawWave(graphics, center, ring, Restored, 128);

            float rise = SmoothStep(Math.Min(1f, progress / 0.28f));
            float settle = SmoothStep(Math.Max(0f, Math.Min(1f, (progress - 0.28f) / 0.32f)));
            float scale = 0.8f + 0.29f * rise - 0.09f * settle;
            Color accent = Color.FromArgb((int)Math.Round(255 * (0.28f + 0.72f * rise)), Restored);
            GraphicsState glyph = graphics.Save();
            graphics.TranslateTransform(center, LinkCenterY);
            graphics.ScaleTransform(scale, scale);
            graphics.TranslateTransform(-center, -LinkCenterY);
            DrawLinkGlyph(graphics, icon, accent, center);
            graphics.Restore(glyph);
        }

        private static float SmoothStep(float progress)
        {
            return progress * progress * (3f - 2f * progress);
        }

        private static void DrawGlow(Graphics graphics, float center, float width, Color glow)
        {
            using (var ellipse = new GraphicsPath())
            {
                ellipse.AddEllipse(center - width / 2f, -4, width, 41);
                using (var brush = new PathGradientBrush(ellipse))
                {
                    brush.CenterColor = glow;
                    brush.SurroundColors = new[] { Color.FromArgb(0, glow) };
                    graphics.FillPath(brush, ellipse);
                }
            }
        }

        private static void DrawLinkGlyph(Graphics graphics, GraphicsPath icon, Color accent, float center)
        {
            GraphicsState state = graphics.Save();
            RectangleF bounds = icon.GetBounds();
            graphics.TranslateTransform(center - bounds.Left - bounds.Width / 2, LinkCenterY - bounds.Top - bounds.Height / 2);
            using (var fill = new SolidBrush(accent))
                graphics.FillPath(fill, icon);
            graphics.Restore(state);
        }

        private static float WaveStrength(float phase)
        {
            return (float)Math.Sin(Math.PI * phase);
        }

        private static void DrawWave(Graphics graphics, float center, float phase, Color accent, int peakOpacity)
        {
            if (phase <= 0f || phase >= 1f)
                return;
            float width = 25f + 50f * phase;
            float height = 18f + 15f * phase;
            using (var pen = new Pen(Color.FromArgb((int)(peakOpacity * WaveStrength(phase)), accent)))
                graphics.DrawEllipse(pen, center - width / 2f, LinkCenterY - height / 2f, width, height);
        }
    }
}
