#nullable enable
using System;
using Microsoft.Xna.Framework;

namespace CraftFlow.UI.Theme;

public static class AnimationHelper
{
    public static float Damp(float current, float target, float lambda, float deltaTime)
    {
        if (MathF.Abs(target - current) < 0.0005f)
            return target;

        float factor = 1f - MathF.Exp(-lambda * MathHelper.Clamp(deltaTime, 0f, 0.1f));
        return MathHelper.Lerp(current, target, factor);
    }

    public static Vector2 Damp(Vector2 current, Vector2 target, float lambda, float deltaTime)
    {
        if (Vector2.DistanceSquared(current, target) < 0.001f)
            return target;

        float factor = 1f - MathF.Exp(-lambda * MathHelper.Clamp(deltaTime, 0f, 0.1f));
        return Vector2.Lerp(current, target, factor);
    }

    public static Color DampColor(Color current, Color target, float lambda, float deltaTime)
    {
        float factor = 1f - MathF.Exp(-lambda * MathHelper.Clamp(deltaTime, 0f, 0.1f));
        return Color.Lerp(current, target, factor);
    }
}
