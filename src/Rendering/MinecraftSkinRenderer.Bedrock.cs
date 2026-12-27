using System;
using System.Collections.Generic;

namespace DesktopPet.Wpf
{
    internal sealed partial class MinecraftSkinRenderer
    {
        private void RenderBedrockModel(McPetPose pose, float t, float energy, float beat, double lookX, double lookY,
            float bodyYOffset, Mat3 charCamRot, Vec3 charCamCenter,
            BedrockModelData modelOverride = null, List<Tex2D> texturesOverride = null,
            int textureIndexOverride = -1, bool allowAnimOverride = true)
        {
            BedrockModelData prevModel = bedrockModel;
            int prevTexIdx = activeBedrockTextureIndex;
            bool hasOverride = modelOverride != null && texturesOverride != null && texturesOverride.Count > 0;
            if (hasOverride)
            {
                reusablePrevBedrockTextures.Clear();
                reusablePrevBedrockTextures.AddRange(bedrockTextures);
                bedrockModel = modelOverride;
                bedrockTextures.Clear();
                bedrockTextures.AddRange(texturesOverride);
                if (textureIndexOverride >= 0) activeBedrockTextureIndex = textureIndexOverride;
            }

            try
            {
                if (bedrockModel == null || bedrockTextures.Count == 0) return;

                string animName = null;
                float sampleTime = t;

                if (allowAnimOverride && !string.IsNullOrEmpty(bedrockOneShotAnim) &&
                    bedrockModel.Animations.ContainsKey(bedrockOneShotAnim))
                {
                    if (bedrockOneShotStartTime < 0f) bedrockOneShotStartTime = t;
                    float elapsed = Math.Max(0f, t - bedrockOneShotStartTime);
                    if (elapsed < bedrockOneShotDuration)
                    {
                        animName = bedrockOneShotAnim;
                        sampleTime = elapsed;
                    }
                    else
                    {
                        ClearBedrockOneShot();
                    }
                }

                if (string.IsNullOrEmpty(animName))
                {
                    animName = allowAnimOverride && !string.IsNullOrEmpty(BedrockAnimationOverride) &&
                        bedrockModel.Animations.ContainsKey(BedrockAnimationOverride)
                        ? BedrockAnimationOverride
                        : BedrockAnimationPlayer.ResolveAnimationName(bedrockModel, pose);

                    if (allowAnimOverride && !string.IsNullOrEmpty(animName))
                    {
                        if (!string.Equals(lastAutoBedrockAnim, animName, StringComparison.OrdinalIgnoreCase))
                        {
                            lastAutoBedrockAnim = animName;
                            lastAutoBedrockAnimStartTime = t;
                        }
                        BedrockAnimation trackAnim;
                        if (bedrockModel.Animations.TryGetValue(animName, out trackAnim) &&
                            !string.Equals(trackAnim.Loop, "loop", StringComparison.OrdinalIgnoreCase) &&
                            !string.Equals(trackAnim.Loop, "true", StringComparison.OrdinalIgnoreCase))
                        {
                            sampleTime = Math.Max(0f, t - lastAutoBedrockAnimStartTime);
                        }
                    }
                }

                Dictionary<string, BedrockBonePose> bonePoses = null;
                if (!string.IsNullOrEmpty(animName))
                {
                    BedrockAnimation anim;
                    if (bedrockModel.Animations.TryGetValue(animName, out anim))
                        bonePoses = bedrockAnimPlayer.SampleWithAmbientParallels(bedrockModel, anim, sampleTime);
                }

                const float modelScale = 0.80f;
                Mat3 rootRot = Mat3.RotY((float)Math.PI);
                Vec3 rootPos = new Vec3(0f, 0f, 0f);
                Vec3 zeroPivot = new Vec3(0f, 0f, 0f);

                foreach (var rootBone in bedrockModel.RootBones)
                {
                    RenderBedrockBone(rootBone, zeroPivot, rootPos, rootRot, modelScale, bonePoses, lookX, lookY, charCamRot, charCamCenter);
                }
            }
            finally
            {
                if (hasOverride)
                {
                    bedrockModel = prevModel;
                    bedrockTextures.Clear();
                    bedrockTextures.AddRange(reusablePrevBedrockTextures);
                    reusablePrevBedrockTextures.Clear();
                    activeBedrockTextureIndex = prevTexIdx;
                }
            }
        }

        private void RenderBedrockBone(BedrockBone bone, Vec3 parentPivot, Vec3 parentWorldPos, Mat3 parentWorldRot,
            float modelScale, Dictionary<string, BedrockBonePose> bonePoses, double lookX, double lookY,
            Mat3 charCamRot, Vec3 charCamCenter, int depth = 0)
        {
            if (bone == null || !bone.Visible || depth > 64) return;

            BedrockBonePose bp = BedrockBonePose.Identity;
            if (bonePoses != null)
            {
                BedrockBonePose found;
                if (bonePoses.TryGetValue(bone.Uuid, out found) ||
                    (!string.IsNullOrEmpty(bone.Name) && bonePoses.TryGetValue(bone.Name, out found)))
                {
                    bp = found;
                }
            }

            const float Deg2Rad = (float)(Math.PI / 180.0);
            // Bedrock 动画关键帧的 X/Y 旋转与 X 位移符号与右手系相反
            float rx = (bone.RotX - bp.Rx) * Deg2Rad;
            float ry = (bone.RotY - bp.Ry) * Deg2Rad;
            float rz = (bone.RotZ + bp.Rz) * Deg2Rad;

            if (string.Equals(bone.Name, "Head", StringComparison.OrdinalIgnoreCase))
            {
                rx += (float)(-lookY * 0.25);
                ry += (float)(-lookX * 0.38);
            }

            Vec3 localOffset = new Vec3(
                (bone.PivotX - parentPivot.X - bp.Px) * modelScale,
                (bone.PivotY - parentPivot.Y + bp.Py) * modelScale,
                (bone.PivotZ - parentPivot.Z + bp.Pz) * modelScale);

            Vec3 worldPos = parentWorldPos + parentWorldRot.Transform(localOffset);
            Mat3 worldRot = parentWorldRot;
            if (Math.Abs(rx) > 1e-5f || Math.Abs(ry) > 1e-5f || Math.Abs(rz) > 1e-5f)
            {
                Mat3 localRot = Mat3.RotX(rx);
                if (Math.Abs(ry) > 1e-5f) localRot = Mat3.Mul(Mat3.RotY(ry), localRot);
                if (Math.Abs(rz) > 1e-5f) localRot = Mat3.Mul(Mat3.RotZ(rz), localRot);
                worldRot = Mat3.Mul(parentWorldRot, localRot);
            }

            Vec3 curPivot = new Vec3(bone.PivotX, bone.PivotY, bone.PivotZ);
            foreach (var cube in bone.Cubes)
            {
                DrawBedrockCube(cube, curPivot, worldPos, worldRot, modelScale, bp, charCamRot, charCamCenter);
            }

            foreach (var child in bone.Children)
            {
                RenderBedrockBone(child, curPivot, worldPos, worldRot, modelScale, bonePoses, lookX, lookY, charCamRot, charCamCenter, depth + 1);
            }
        }

        private void DrawBedrockCube(BedrockCube cube, Vec3 bonePivot, Vec3 boneWorldPos, Mat3 boneWorldRot,
            float modelScale, BedrockBonePose bp, Mat3 charCamRot, Vec3 charCamCenter)
        {
            if (cube == null || !cube.Visible) return;

            float sx = modelScale * bp.Sx;
            float sy = modelScale * bp.Sy;
            float sz = modelScale * bp.Sz;
            float inf = cube.Inflate;

            float x0 = (cube.FromX - inf - cube.PivotX) * sx;
            float y0 = (cube.FromY - inf - cube.PivotY) * sy;
            float z0 = (cube.FromZ - inf - cube.PivotZ) * sz;
            float x1 = (cube.ToX + inf - cube.PivotX) * sx;
            float y1 = (cube.ToY + inf - cube.PivotY) * sy;
            float z1 = (cube.ToZ + inf - cube.PivotZ) * sz;

            Vec3 cubeRelPivot = new Vec3(
                (cube.PivotX - bonePivot.X) * sx,
                (cube.PivotY - bonePivot.Y) * sy,
                (cube.PivotZ - bonePivot.Z) * sz);
            Vec3 cubeWorldPos = boneWorldPos + boneWorldRot.Transform(cubeRelPivot);
            Mat3 cubeWorldRot = boneWorldRot;
            if (Math.Abs(cube.RotX) > 1e-5f || Math.Abs(cube.RotY) > 1e-5f || Math.Abs(cube.RotZ) > 1e-5f)
            {
                const float Deg2Rad = (float)(Math.PI / 180.0);
                Mat3 cubeRot = Math.Abs(cube.RotX) > 1e-5f ? Mat3.RotX(cube.RotX * Deg2Rad) : Mat3.RotX(0f);
                if (Math.Abs(cube.RotY) > 1e-5f) cubeRot = Mat3.Mul(Mat3.RotY(cube.RotY * Deg2Rad), cubeRot);
                if (Math.Abs(cube.RotZ) > 1e-5f) cubeRot = Mat3.Mul(Mat3.RotZ(cube.RotZ * Deg2Rad), cubeRot);
                cubeWorldRot = Mat3.Mul(boneWorldRot, cubeRot);
            }

            DrawBedrockQuad(new Vec3(x0, y1, z1), new Vec3(x1, y1, z1), new Vec3(x1, y0, z1), new Vec3(x0, y0, z1),
                cube.South, 1.00f, cubeWorldRot, cubeWorldPos, charCamRot, charCamCenter);
            DrawBedrockQuad(new Vec3(x1, y1, z0), new Vec3(x0, y1, z0), new Vec3(x0, y0, z0), new Vec3(x1, y0, z0),
                cube.North, 0.88f, cubeWorldRot, cubeWorldPos, charCamRot, charCamCenter);
            DrawBedrockQuad(new Vec3(x1, y1, z1), new Vec3(x1, y1, z0), new Vec3(x1, y0, z0), new Vec3(x1, y0, z1),
                cube.East, 0.90f, cubeWorldRot, cubeWorldPos, charCamRot, charCamCenter);
            DrawBedrockQuad(new Vec3(x0, y1, z0), new Vec3(x0, y1, z1), new Vec3(x0, y0, z1), new Vec3(x0, y0, z0),
                cube.West, 0.90f, cubeWorldRot, cubeWorldPos, charCamRot, charCamCenter);
            DrawBedrockQuad(new Vec3(x0, y1, z0), new Vec3(x1, y1, z0), new Vec3(x1, y1, z1), new Vec3(x0, y1, z1),
                cube.Up, 1.05f, cubeWorldRot, cubeWorldPos, charCamRot, charCamCenter);
            DrawBedrockQuad(new Vec3(x0, y0, z1), new Vec3(x1, y0, z1), new Vec3(x1, y0, z0), new Vec3(x0, y0, z0),
                cube.Down, 0.74f, cubeWorldRot, cubeWorldPos, charCamRot, charCamCenter);
        }

        private void DrawBedrockQuad(Vec3 v0, Vec3 v1, Vec3 v2, Vec3 v3, BedrockFaceUv face, float shade,
            Mat3 worldRot, Vec3 worldPos, Mat3 camRot, Vec3 camCenter)
        {
            if (!face.Enabled || bedrockModel == null) return;
            int texIdx = activeBedrockTextureIndex > 0 ? activeBedrockTextureIndex : face.TextureIndex;
            if (texIdx < 0 || texIdx >= bedrockTextures.Count) texIdx = 0;
            Tex2D tex = GetOrLoadBedrockTexture(bedrockModel, bedrockTextures, texIdx);
            if (tex == null && texIdx != 0) tex = GetOrLoadBedrockTexture(bedrockModel, bedrockTextures, 0);
            if (tex == null) return;

            Vec3 c0 = camRot.Transform((worldPos + worldRot.Transform(v0)) - camCenter);
            Vec3 c1 = camRot.Transform((worldPos + worldRot.Transform(v1)) - camCenter);
            Vec3 c2 = camRot.Transform((worldPos + worldRot.Transform(v2)) - camCenter);
            Vec3 c3 = camRot.Transform((worldPos + worldRot.Transform(v3)) - camCenter);
            Vec3 n = Vec3.Cross(c1 - c0, c2 - c0);
            if (n.X * (-c0.X) + n.Y * (-c0.Y) + n.Z * (frameCamDist - c0.Z) >= 0f) return;

            float invW = 1f / Math.Max(1, bedrockModel.TexWidth);
            float invH = 1f / Math.Max(1, bedrockModel.TexHeight);
            float u1 = face.U1 * invW;
            float v1t = face.V1 * invH;
            float u2 = face.U2 * invW;
            float v2t = face.V2 * invH;

            ProjVert p0 = Project(c0), p1 = Project(c1), p2 = Project(c2), p3 = Project(c3);
            RasterTriangle(p0, p1, p2, u1, v1t, u2, v1t, u2, v2t, tex, 0, 0, tex.W, tex.H, shade);
            RasterTriangle(p0, p2, p3, u1, v1t, u2, v2t, u1, v2t, tex, 0, 0, tex.W, tex.H, shade);
        }


        private void DrawSkinBox(float w, float h, float d, int uvX, int uvY, float inflate,
            Vec3 offset, Vec3 pivot, float rx, float ry, float rz, Mat3 camRot, Vec3 camCenter)
        {
            float hw = w * 0.5f + inflate, hh = h * 0.5f + inflate, hd = d * 0.5f + inflate;
            float ox = offset.X, oy = offset.Y, oz = offset.Z;
            Mat3 boneRot = Mat3.Mul(Mat3.RotY(ry), Mat3.Mul(Mat3.RotX(rx), Mat3.RotZ(rz)));
            int iw = (int)w, ih = (int)h, id = (int)d;

            DrawSkinQuad(new Vec3(ox - hw, oy + hh, oz + hd), new Vec3(ox + hw, oy + hh, oz + hd), new Vec3(ox + hw, oy - hh, oz + hd), new Vec3(ox - hw, oy - hh, oz + hd),
                (uvX + id) * uvScale, (uvY + id) * uvScale, iw * uvScale, ih * uvScale, 1.00f, boneRot, pivot, camRot, camCenter);
            DrawSkinQuad(new Vec3(ox + hw, oy + hh, oz - hd), new Vec3(ox - hw, oy + hh, oz - hd), new Vec3(ox - hw, oy - hh, oz - hd), new Vec3(ox + hw, oy - hh, oz - hd),
                (uvX + id + iw + id) * uvScale, (uvY + id) * uvScale, iw * uvScale, ih * uvScale, 0.82f, boneRot, pivot, camRot, camCenter);
            DrawSkinQuad(new Vec3(ox + hw, oy + hh, oz + hd), new Vec3(ox + hw, oy + hh, oz - hd), new Vec3(ox + hw, oy - hh, oz - hd), new Vec3(ox + hw, oy - hh, oz + hd),
                (uvX + id + iw) * uvScale, (uvY + id) * uvScale, id * uvScale, ih * uvScale, 0.90f, boneRot, pivot, camRot, camCenter);
            DrawSkinQuad(new Vec3(ox - hw, oy + hh, oz - hd), new Vec3(ox - hw, oy + hh, oz + hd), new Vec3(ox - hw, oy - hh, oz + hd), new Vec3(ox - hw, oy - hh, oz - hd),
                uvX * uvScale, (uvY + id) * uvScale, id * uvScale, ih * uvScale, 0.88f, boneRot, pivot, camRot, camCenter);
            DrawSkinQuad(new Vec3(ox - hw, oy + hh, oz - hd), new Vec3(ox + hw, oy + hh, oz - hd), new Vec3(ox + hw, oy + hh, oz + hd), new Vec3(ox - hw, oy + hh, oz + hd),
                (uvX + id) * uvScale, uvY * uvScale, iw * uvScale, id * uvScale, 1.05f, boneRot, pivot, camRot, camCenter);
            DrawSkinQuad(new Vec3(ox - hw, oy - hh, oz + hd), new Vec3(ox + hw, oy - hh, oz + hd), new Vec3(ox + hw, oy - hh, oz - hd), new Vec3(ox - hw, oy - hh, oz - hd),
                (uvX + id + iw) * uvScale, uvY * uvScale, iw * uvScale, id * uvScale, 0.72f, boneRot, pivot, camRot, camCenter);
        }

        private void DrawSkinQuad(Vec3 v0, Vec3 v1, Vec3 v2, Vec3 v3, int u0Px, int v0Px, int uwPx, int vhPx,
            float shade, Mat3 boneRot, Vec3 pivot, Mat3 camRot, Vec3 camCenter)
        {
            if (skinTex == null) return;
            Vec3 c0 = camRot.Transform((pivot + boneRot.Transform(v0)) - camCenter);
            Vec3 c1 = camRot.Transform((pivot + boneRot.Transform(v1)) - camCenter);
            Vec3 c2 = camRot.Transform((pivot + boneRot.Transform(v2)) - camCenter);
            Vec3 c3 = camRot.Transform((pivot + boneRot.Transform(v3)) - camCenter);
            Vec3 n = Vec3.Cross(c1 - c0, c2 - c0);
            if (n.X * (-c0.X) + n.Y * (-c0.Y) + n.Z * (frameCamDist - c0.Z) >= 0f) return;

            ProjVert p0 = Project(c0), p1 = Project(c1), p2 = Project(c2), p3 = Project(c3);
            RasterTriangle(p0, p1, p2, 0f, 0f, 1f, 0f, 1f, 1f, skinTex, u0Px, v0Px, uwPx, vhPx, shade);
            RasterTriangle(p0, p2, p3, 0f, 0f, 1f, 1f, 0f, 1f, skinTex, u0Px, v0Px, uwPx, vhPx, shade);
        }

    }
}
