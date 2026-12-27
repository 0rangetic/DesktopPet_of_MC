using System;

namespace DesktopPet.Wpf
{
    internal sealed partial class MinecraftSkinRenderer
    {
        private static SceneBlock MakeGridCube(float cx, float cy, float cz, float size, Tex2D top, Tex2D bottom, Tex2D side)
        {
            return new SceneBlock
            {
                Center = new Vec3(cx, cy, cz),
                Size = new Vec3(size, size, size),
                Top = top,
                Bottom = bottom,
                Side = side
            };
        }

        private void DrawTexturedBlock(SceneBlock b, Mat3 rot, Mat3 camRot, Vec3 camCenter, bool emissive = false)
        {
            float hw = b.Size.X * 0.5f, hh = b.Size.Y * 0.5f, hd = b.Size.Z * 0.5f;
            Vec3 p = b.Center;

            float sf = emissive ? 1.06f : 0.96f, sb = emissive ? 1.04f : 0.80f;
            float sr = emissive ? 1.05f : 0.88f, sl = emissive ? 1.05f : 0.85f;
            float st = emissive ? 1.08f : 1.04f, sbot = emissive ? 1.00f : 0.70f;
            DrawFullTexQuad(new Vec3(-hw, hh, hd), new Vec3(hw, hh, hd), new Vec3(hw, -hh, hd), new Vec3(-hw, -hh, hd), b.Side, sf, rot, p, camRot, camCenter);
            DrawFullTexQuad(new Vec3(hw, hh, -hd), new Vec3(-hw, hh, -hd), new Vec3(-hw, -hh, -hd), new Vec3(hw, -hh, -hd), b.Side, sb, rot, p, camRot, camCenter);
            DrawFullTexQuad(new Vec3(hw, hh, hd), new Vec3(hw, hh, -hd), new Vec3(hw, -hh, -hd), new Vec3(hw, -hh, hd), b.Side, sr, rot, p, camRot, camCenter);
            DrawFullTexQuad(new Vec3(-hw, hh, -hd), new Vec3(-hw, hh, hd), new Vec3(-hw, -hh, hd), new Vec3(-hw, -hh, -hd), b.Side, sl, rot, p, camRot, camCenter);
            DrawFullTexQuad(new Vec3(-hw, hh, -hd), new Vec3(hw, hh, -hd), new Vec3(hw, hh, hd), new Vec3(-hw, hh, hd), b.Top, st, rot, p, camRot, camCenter);
            DrawFullTexQuad(new Vec3(-hw, -hh, hd), new Vec3(hw, -hh, hd), new Vec3(hw, -hh, -hd), new Vec3(-hw, -hh, -hd), b.Bottom, sbot, rot, p, camRot, camCenter);
        }

        private float GetCurrentCamDist()
        {
            bool isLitematic = SceneEnabled && string.Equals(ScenePreset, "litematic", StringComparison.OrdinalIgnoreCase) && loadedLitematic != null;
            return isLitematic
                ? (cachedScene != null ? Math.Max(220f, cachedScene.BoundsRadius * 3.15f) : 220f)
                : 110f;
        }

        private void DrawCrossPlant(float centerX, float baseY, float centerZ, float width, float height, Tex2D tex, Mat3 camRot, Vec3 camCenter)
        {
            if (tex == null) return;
            float r = width * 0.5f * 0.70710678f;
            Vec3 pivot = new Vec3(centerX, baseY + height * 0.5f, centerZ);
            float hh = height * 0.5f;
            Mat3 identity = Mat3.RotY(0f);

            // 平面 1（东北-西南对角，正反双面）
            DrawFullTexQuad(new Vec3(-r, hh, -r), new Vec3(r, hh, r), new Vec3(r, -hh, r), new Vec3(-r, -hh, -r), tex, 0.98f, identity, pivot, camRot, camCenter);
            DrawFullTexQuad(new Vec3(r, hh, r), new Vec3(-r, hh, -r), new Vec3(-r, -hh, -r), new Vec3(r, -hh, r), tex, 0.98f, identity, pivot, camRot, camCenter);

            // 平面 2（西北-东南对角，正反双面）
            DrawFullTexQuad(new Vec3(-r, hh, r), new Vec3(r, hh, -r), new Vec3(r, -hh, -r), new Vec3(-r, -hh, r), tex, 0.94f, identity, pivot, camRot, camCenter);
            DrawFullTexQuad(new Vec3(r, hh, -r), new Vec3(-r, hh, r), new Vec3(-r, -hh, r), new Vec3(r, -hh, -r), tex, 0.94f, identity, pivot, camRot, camCenter);
        }

        private void DrawFullTexQuad(Vec3 v0, Vec3 v1, Vec3 v2, Vec3 v3, Tex2D tex, float shade, Mat3 rot, Vec3 pivot, Mat3 camRot, Vec3 camCenter)
        {
            if (tex == null) return;
            Vec3 c0 = camRot.Transform((pivot + rot.Transform(v0)) - camCenter);
            Vec3 c1 = camRot.Transform((pivot + rot.Transform(v1)) - camCenter);
            Vec3 c2 = camRot.Transform((pivot + rot.Transform(v2)) - camCenter);
            Vec3 c3 = camRot.Transform((pivot + rot.Transform(v3)) - camCenter);
            Vec3 n = Vec3.Cross(c1 - c0, c2 - c0);
            if (n.X * (-c0.X) + n.Y * (-c0.Y) + n.Z * (frameCamDist - c0.Z) >= 0f) return;

            ProjVert p0 = Project(c0), p1 = Project(c1), p2 = Project(c2), p3 = Project(c3);
            RasterTriangle(p0, p1, p2, 0f, 0f, 1f, 0f, 1f, 1f, tex, 0, 0, tex.W, tex.H, shade);
            RasterTriangle(p0, p2, p3, 0f, 0f, 1f, 1f, 0f, 1f, tex, 0, 0, tex.W, tex.H, shade);
        }


        private ProjVert Project(Vec3 cp)
        {
            float zc = Math.Max(20f, frameCamDist - cp.Z);
            float invZ = 1f / zc;
            return new ProjVert
            {
                X = frameHalfW + cp.X * invZ * frameFov,
                Y = frameCenterY - cp.Y * invZ * frameFov,
                Z = cp.Z,
                InvZ = invZ
            };
        }

        private void RasterTriangle(ProjVert p0, ProjVert p1, ProjVert p2,
            float tu0, float tv0, float tu1, float tv1, float tu2, float tv2,
            Tex2D tex, int u0Px, int v0Px, int uwPx, int vhPx, float shade)
        {
            int minX = Math.Max(0, (int)Math.Floor(Math.Min(p0.X, Math.Min(p1.X, p2.X))));
            int maxX = Math.Min(ssW - 1, (int)Math.Ceiling(Math.Max(p0.X, Math.Max(p1.X, p2.X))));
            int minY = Math.Max(0, (int)Math.Floor(Math.Min(p0.Y, Math.Min(p1.Y, p2.Y))));
            int maxY = Math.Min(ssH - 1, (int)Math.Ceiling(Math.Max(p0.Y, Math.Max(p1.Y, p2.Y))));
            if (minX > maxX || minY > maxY) return;
            if (minY < frameMinY) frameMinY = minY;
            if (maxY > frameMaxY) frameMaxY = maxY;

            float denom = (p1.Y - p2.Y) * (p0.X - p2.X) + (p2.X - p1.X) * (p0.Y - p2.Y);
            if (Math.Abs(denom) < 1e-6f) return;
            float invDenom = 1f / denom;

            // 将纹理宽高提前合并到透视校正重心坐标系数中，减少内层循环乘法
            float p0u = tu0 * uwPx * p0.InvZ, p0v = tv0 * vhPx * p0.InvZ;
            float p1u = tu1 * uwPx * p1.InvZ, p1v = tv1 * vhPx * p1.InvZ;
            float p2u = tu2 * uwPx * p2.InvZ, p2v = tv2 * vhPx * p2.InvZ;
            byte[] tBgra = tex.Bgra;
            byte[] dstBgra = ssBgra;
            float[] zBuf = ssZBuf;
            int tw = tex.W, th = tex.H;
            int w = ssW;

            float sB = shade * curLightB;
            float sG = shade * curLightG;
            float sR = shade * curLightR;

            float dw0dx = (p1.Y - p2.Y) * invDenom;
            float dw0dy = (p2.X - p1.X) * invDenom;
            float dw1dx = (p2.Y - p0.Y) * invDenom;
            float dw1dy = (p0.X - p2.X) * invDenom;
            float dw2dx = -dw0dx - dw1dx;
            float dw2dy = -dw0dy - dw1dy;

            float dinvZdx = dw0dx * p0.InvZ + dw1dx * p1.InvZ + dw2dx * p2.InvZ;
            float duZdx = dw0dx * p0u + dw1dx * p1u + dw2dx * p2u;
            float dvZdx = dw0dx * p0v + dw1dx * p1v + dw2dx * p2v;

            float baseX = minX + 0.5f;
            float baseY = minY + 0.5f;
            float rowW0 = ((p1.Y - p2.Y) * (baseX - p2.X) + (p2.X - p1.X) * (baseY - p2.Y)) * invDenom;
            float rowW1 = ((p2.Y - p0.Y) * (baseX - p2.X) + (p0.X - p2.X) * (baseY - p2.Y)) * invDenom;
            float rowW2 = 1f - rowW0 - rowW1;
            int spanW = maxX - minX;

            const float eps = -1e-3f;
            for (int y = minY; y <= maxY; y++, rowW0 += dw0dy, rowW1 += dw1dy, rowW2 += dw2dy)
            {
                // 解析求 3 条边不等式 w_i + dw_idx * t >= eps 在 [0, spanW] 上的交集，直接跳过空白像素
                float tMin = 0f;
                float tMax = spanW;

                if (Math.Abs(dw0dx) > 1e-8f)
                {
                    float t = (eps - rowW0) / dw0dx;
                    if (dw0dx > 0f) { if (t > tMin) tMin = t; }
                    else { if (t < tMax) tMax = t; }
                }
                else if (rowW0 < eps) continue;

                if (Math.Abs(dw1dx) > 1e-8f)
                {
                    float t = (eps - rowW1) / dw1dx;
                    if (dw1dx > 0f) { if (t > tMin) tMin = t; }
                    else { if (t < tMax) tMax = t; }
                }
                else if (rowW1 < eps) continue;

                if (Math.Abs(dw2dx) > 1e-8f)
                {
                    float t = (eps - rowW2) / dw2dx;
                    if (dw2dx > 0f) { if (t > tMin) tMin = t; }
                    else { if (t < tMax) tMax = t; }
                }
                else if (rowW2 < eps) continue;

                if (tMin > tMax) continue;

                int xStartOff = (int)Math.Floor(tMin);
                if (xStartOff < 0) xStartOff = 0;
                int xEndOff = (int)Math.Ceiling(tMax);
                if (xEndOff > spanW) xEndOff = spanW;
                if (xStartOff > xEndOff) continue;

                int xStart = minX + xStartOff;
                int xEnd = minX + xEndOff;

                float w0 = rowW0 + dw0dx * xStartOff;
                float w1 = rowW1 + dw1dx * xStartOff;
                float w2 = rowW2 + dw2dx * xStartOff;
                float invZ = w0 * p0.InvZ + w1 * p1.InvZ + w2 * p2.InvZ;
                float uZ = w0 * p0u + w1 * p1u + w2 * p2u;
                float vZ = w0 * p0v + w1 * p1v + w2 * p2v;
                int idx = y * w + xStart;

                for (int x = xStart; x <= xEnd; x++, idx++, w0 += dw0dx, w1 += dw1dx, w2 += dw2dx, invZ += dinvZdx, uZ += duZdx, vZ += dvZdx)
                {
                    if (w0 < eps || w1 < eps || w2 < eps) continue;
                    if (invZ <= 1e-9f || invZ <= zBuf[idx]) continue;

                    float zRecip = 1f / invZ;
                    int tx = u0Px + (int)(uZ * zRecip);
                    int ty = v0Px + (int)(vZ * zRecip);
                    if (tx < 0) tx = 0; else if (tx >= tw) tx = tw - 1;
                    if (ty < 0) ty = 0; else if (ty >= th) ty = th - 1;

                    int sIdx = (ty * tw + tx) * 4;
                    byte srcA = tBgra[sIdx + 3];
                    if (srcA <= 20) continue;

                    int dIdx = idx * 4;
                    if (srcA >= 245 || dstBgra[dIdx + 3] == 0)
                    {
                        zBuf[idx] = invZ;
                        dstBgra[dIdx] = ClampByte(tBgra[sIdx] * sB);
                        dstBgra[dIdx + 1] = ClampByte(tBgra[sIdx + 1] * sG);
                        dstBgra[dIdx + 2] = ClampByte(tBgra[sIdx + 2] * sR);
                        dstBgra[dIdx + 3] = srcA;
                    }
                    else
                    {
                        // 半透明像素（染色玻璃/冰等）Alpha 混合
                        float a = srcA / 255f;
                        float invA = 1f - a;
                        dstBgra[dIdx] = ClampByte(tBgra[sIdx] * sB * a + dstBgra[dIdx] * invA);
                        dstBgra[dIdx + 1] = ClampByte(tBgra[sIdx + 1] * sG * a + dstBgra[dIdx + 1] * invA);
                        dstBgra[dIdx + 2] = ClampByte(tBgra[sIdx + 2] * sR * a + dstBgra[dIdx + 2] * invA);
                        dstBgra[dIdx + 3] = 255;
                    }
                }
            }
        }

    }
}
