using System.Runtime.InteropServices;
using System.Text;
using TerraFX.Interop.DirectX;
using TerraFX.Interop.Windows;

namespace ActorMorpher.Preview;

// Compiled once on the preparation worker. No device or compiler blobs outlive compilation.
internal sealed class PreviewShaders
{
    internal readonly byte[] Vertex = Compile("VS", "vs_5_0");
    internal readonly byte[] Shadow = Compile("ShadowPS");
    internal readonly byte[] Depth = Compile("DepthPS");
    internal readonly byte[] Opaque = Compile("OpaquePS");
    internal readonly byte[] Transparent = Compile("TransparentPS");
    internal readonly byte[] FullScreen = Compile("FullScreenVS", "vs_5_0");
    internal readonly byte[] Ground = Compile("GroundPS");
    internal readonly byte[] Resolve = Compile("ResolvePS");

    private static unsafe byte[] Compile(string entry, string profile = "ps_5_0")
    {
        var sourceBytes = Encoding.UTF8.GetBytes(Source);
        ID3DBlob* result = null;
        ID3DBlob* errors = null;
        try
        {
            fixed (byte* source = sourceBytes, name = Encoding.ASCII.GetBytes(entry + "\0"),
                target = Encoding.ASCII.GetBytes(profile + "\0"))
            {
                var status = DirectX.D3DCompile(source, (nuint)sourceBytes.Length, null, null, null,
                    (sbyte*)name, (sbyte*)target, 0, 0, &result, &errors);
                if (status.Value < 0)
                    throw new InvalidOperationException(errors == null ? $"Preview shader {entry}: {status.Value:X8}"
                        : Marshal.PtrToStringAnsi((nint)errors->GetBufferPointer()));
            }
            return new ReadOnlySpan<byte>(result->GetBufferPointer(), checked((int)result->GetBufferSize())).ToArray();
        }
        finally
        {
            if (errors != null) errors->Release();
            if (result != null) result->Release();
        }
    }

    private const string Source = """
        cbuffer Camera : register(b0) {
            row_major float4x4 viewProjection;
            row_major float4x4 lightProjection;
            row_major float4x4 inverseViewProjection;
            float4 eyeAndScale;
            float4 groundAndDepth;
            float4 resolveScale;
        };
        cbuffer Material : register(b1) {
            float4 tint;
            float4 highlight;
            float4 flags; // PreviewMaterialKind, color rows, has diffuse, has normal
            float4 layer; // camera depth offset, mirror face decal, face tattoo or hair, skin mask
            float4 palette[32];
            float4 lip;
            float4 paint;
            float4 equipment; // EquipmentShader, legacy vertex mask, normal scale, minimum diffuse
            float4 specularRows[32];
            float4 surfaceRows[32]; // gloss, roughness, metalness
            float4 hairDiffuse; // material color, normal scale
            float4 hair; // head hair, mip bias, vertex alpha blend, alpha threshold
            float4 tiles[32]; // tile layer, influence, sphere layer, sphere strength
            float4 tileMatrices[32];
            float4 maps; // has flow, has catchlight, has index, mip bias
            float4 irisOption;
            float4 irisEmission; // RGB, sphere layer
            float4 scrollRows[32]; // emissive, effect selector
            float4 scrollScales;
            float4 scroll;
        };
        Texture2D diffuseMap : register(t0);
        Texture2D normalMap : register(t1);
        Texture2D maskMap : register(t2);
        Texture2D indexMap : register(t3);
        Texture2D<float> shadowMap : register(t4);
        Texture2D flowMap : register(t8);
        Texture2D catchlightMap : register(t9);
        Texture2DArray tileNormals : register(t10);
        Texture2DArray tileOrb : register(t11);
        Texture2DArray sphereMap : register(t12);
        SamplerState surfaceSampler : register(s0);
        SamplerState indexSampler : register(s1);
        SamplerComparisonState shadowSampler : register(s2);
        SamplerState decalSampler : register(s3);
        static const int Diffuse = 1, Skin = 2, Hair = 3, Iris = 4, Tattoo = 5, Character = 6, EyeOcclusion = 7, Reflection = 8;
        static const int Legacy = 1, LegacyCompatibility = 2, Modern = 3;
        static const float3 key = normalize(float3(3, 5, 4));
        static const float3 fill = normalize(float3(-3, 2, 3));
        static const float3 rim = normalize(float3(1, 3, -4));

        float3 linearColor(float3 color) {
            return lerp(color / 12.92, pow(max(0, (color + 0.055) / 1.055), 2.4), step(0.04045, color));
        }
        float3 displayColor(float3 color) {
            return lerp(color * 12.92, 1.055 * pow(max(0, color), 1.0 / 2.4) - 0.055, step(0.0031308, color));
        }

        struct Input {
            float3 position : POSITION; float3 normal : NORMAL;
            float2 uv : TEXCOORD0; float4 color : COLOR; float2 uv2 : TEXCOORD1;
            float3 hairFlow : TEXCOORD2;
        };
        struct Surface {
            float4 position : SV_POSITION;
            float3 world : TEXCOORD0;
            float3 normal : TEXCOORD1;
            float2 uv : TEXCOORD2;
            float4 vertexColor : TEXCOORD3;
            float2 uv2 : TEXCOORD4;
            float3 hairFlow : TEXCOORD5;
        };
        Surface VS(Input v) {
            Surface o;
            o.position = mul(float4(v.position, 1), viewProjection);
            // groundAndDepth.w is nonzero only when comparing clothing against body skin.
            o.position.z += groundAndDepth.w * layer.x / max(0.00001, o.position.w + layer.x);
            o.world = v.position;
            o.normal = v.normal;
            o.uv = v.uv;
            o.vertexColor = float4(v.color.rgb * v.color.rgb, v.color.a);
            o.uv2 = hair.x > 0 && all(v.uv2 == -1) ? v.uv : v.uv2;
            o.hairFlow = v.hairFlow * rsqrt(max(1e-20, dot(v.hairFlow, v.hairFlow)));
            return o;
        }

        float opacity(int kind, Surface i, float4 diffuse, float4 normal, bool shadowPass) {
            // Near-opaque skin mips must still write depth in front of translucent hair.
            if (kind == Skin) return step(0.5, diffuse.a);
            if (hair.x > 0) {
                // Use filtered coverage for distant strands. The cached shadow is independent of the camera.
                float coverageBias = shadowPass || resolveScale.x > 1 ? hair.y - 4 : 0;
                float coverage = normalMap.SampleBias(surfaceSampler, i.uv2, coverageBias).a
                    * lerp(i.vertexColor.a, 1, hair.z);
                if (coverage < 16.0 / 255) return 0;
                return hair.w > 0 ? saturate(coverage / hair.w) : coverage;
            }
            if (kind == Hair) return layer.z > 0 ? normalMap.SampleBias(surfaceSampler, i.uv, -4).a : normal.a;
            if (kind == Tattoo) return layer.z > 0 ? normal.a * i.vertexColor.a : normal.a;
            if (kind == Character && maps.z == 0 && flags.z > 0) return diffuse.a;
            if (kind == Character) return flags.w > 0 ? normal.b : 1;
            if (kind == Reflection) return 1;
            if (kind == Iris && flags.z == 0) return flags.w > 0 ? normal.b : 1;
            return kind == 0 ? 1 : diffuse.a;
        }
        void ShadowPS(Surface i) {
            clip(opacity(int(flags.x), i, diffuseMap.Sample(surfaceSampler, i.uv),
                         normalMap.Sample(surfaceSampler, i.uv), true) - 0.5);
        }

        float visibility(float3 position, float3 normal, float radius) {
            float3 lightPos = mul(float4(position + normal * eyeAndScale.w * 0.0014, 1), lightProjection).xyz;
            float2 uv = lightPos.xy * float2(0.5, -0.5) + 0.5;
            if (any(abs(uv - 0.5) > 0.5)) return 1;
            float sum = 0;
            [unroll] for (int y = -1; y <= 1; ++y)
                [unroll] for (int x = -1; x <= 1; ++x)
                    sum += shadowMap.SampleCmpLevelZero(shadowSampler, uv + float2(x, y) * radius, lightPos.z - 0.0004);
            return sum / 9;
        }

        float3 baseColor(int kind, Surface i, float4 diffuse, float4 normal, float4 mask) {
            // Colors are composed in the same packed channels as the CPU path, then lit in linear space.
            if (kind == Skin) return diffuse.rgb * lerp(1, tint.rgb, normal.b);
            if (kind == Hair) return lerp(tint.rgb, highlight.rgb, normal.b) * mask.a;
            if (kind == Iris) {
                float3 eye = tint.rgb * i.vertexColor.r + highlight.rgb * i.vertexColor.g;
                eye = lerp(eye, irisOption.rgb, mask.r * irisOption.a);
                return (flags.z > 0 ? diffuse.rgb : 1) * lerp(1, eye, mask.b);
            }
            return kind == Diffuse ? diffuse.rgb : tint.rgb;
        }

        float2 viewUv(float3 n) {
            float3 x = normalize(float3(viewProjection._11, viewProjection._21, viewProjection._31));
            float3 y = normalize(float3(viewProjection._12, viewProjection._22, viewProjection._32));
            return float2(dot(n, x), dot(n, y)) * float2(0.5, -0.5) + 0.5;
        }

        void tileRow(uint row, float2 uv, float2 du, float2 dv, out float4 orb, out float3 detail) {
            orb = float4(1, 0.5, 1, 1);
            detail = float3(0, 0, 1);
            float2 tile = tiles[row].xy;
            if (tile.x < 0) return;
            float4 m = tileMatrices[row];
            float2 scale = max(float2(length(m.xz), length(m.yw)), 1e-6);
            float bias = max(1, min(scale.x, scale.y) / 128) * exp2(maps.w);
            float3 p = float3(dot(m.xy, uv), dot(m.zw, uv), tile.x);
            float2 dx = float2(dot(m.xy, du), dot(m.zw, du)) * bias;
            float2 dy = float2(dot(m.xy, dv), dot(m.zw, dv)) * bias;
            orb = lerp(orb, tileOrb.SampleGrad(surfaceSampler, p, dx, dy), saturate(tile.y));
            float2 xy = tileNormals.SampleGrad(surfaceSampler, p, dx, dy).rg - 0.5;
            float3 direction = normalize(float3(xy * tile.y, sqrt(max(1e-6, 0.25 - dot(xy, xy)))));
            detail = float3(m.xz / scale.x * direction.x + m.yw / scale.y * direction.y, direction.z);
        }

        float3 characterColor(Surface i, float3 diffuse, float3 mask, float normalAlpha,
            out float3 reflection, out float gloss, out float3 detail, out float2 sphere, out float3 emission) {
            emission = 0;
            detail = float3(0, 0, 1);
            sphere = float2(-1, 0);
            // A missing 32-row index carries no row information. Retain the original diffuse.
            if (maps.z == 0 && flags.y == 32) {
                reflection = mask * mask;
                gloss = 22;
                return linearColor(diffuse);
            }
            // Point sample the row pair, then interpolate all its coefficients with the same weight.
            float2 indices = indexMap.SampleLevel(indexSampler, i.uv, 0).rg;
            uint last = (uint)flags.y - 1;
            uint pair = (uint)round(indices.r * 15);
            float t = 1 - indices.g;
            if (maps.z == 0) {
                // Old normal alpha blends within each row pair, snapping gaps to the nearer end.
                uint code = (uint)round(saturate(normalAlpha) * 255);
                uint rem = code % 34;
                pair = code / 34 + (rem >= 26 ? 1 : 0);
                t = rem >= 26 ? 0 : saturate(rem / 17.0);
            }
            uint a = min(pair * 2, last);
            uint b = min(a + 1, last);
            float3 dye = lerp(palette[a].rgb, palette[b].rgb, t);
            reflection = 0;
            gloss = 1;
            // Static scroll emission uses the color table and catchlight independently of the surface mask.
            if (scroll.x > 0) {
                emission = lerp(scrollRows[a].rgb, scrollRows[b].rgb, t);
                float selector = round(scrollRows[a].w);
                if (maps.y > 0 && selector > 0) {
                    float2 scale = selector == 2 ? scrollScales.zw : scrollScales.xy;
                    float3 image = catchlightMap.SampleLevel(surfaceSampler, i.uv2 * scale, 0).rgb;
                    emission *= image * image * tiles[a].w;
                }
            }
            if (equipment.x == 0)
                return linearColor(saturate(sqrt(max(0, dye)) * (flags.z > 0 ? diffuse : 1)));

            float4 spec = lerp(specularRows[a], specularRows[b], t);
            float3 surface = lerp(surfaceRows[a].xyz, surfaceRows[b].xyz, t);
            float3 mask2 = mask * mask;
            float3 diffuse2 = flags.z > 0 ? diffuse * diffuse : 1;
            float4 orbA, orbB;
            float3 detailA, detailB;
            float2 du = ddx(i.uv), dv = ddy(i.uv);
            tileRow(a, i.uv, du, dv, orbA, detailA);
            tileRow(b, i.uv, du, dv, orbB, detailB);
            float4 orb = lerp(orbA, orbB, t);
            detail = normalize(lerp(detailA, detailB, t));
            sphere = float2(tiles[t > 0.5 ? b : a].z, lerp(tiles[a].w, tiles[b].w, t));
            if (scroll.x > 0)
                sphere = round(scrollRows[b].w) > 0 ? tiles[b].zw : float2(-1, 0);
            dye *= orb.b;
            spec.rgb *= orb.a;
            if (equipment.x == Modern) {
                float ao = lerp(equipment.w, 1, mask.b);
                dye *= ao * ao * diffuse2;
                float roughness = surface.y < 0.5 ? 2 * mask.g * surface.y
                    : 1 - 2 * (1 - mask.g) * (1 - surface.y);
                roughness = orb.g <= 0.5 ? lerp(roughness * roughness, roughness, 2 * orb.g)
                    : lerp(roughness, sqrt(max(roughness, 0)), 2 * orb.g - 1);
                float metal = saturate(surface.z);
                gloss = exp2(7 * (1 - saturate(roughness)));
                reflection = spec.rgb * mask2.r * lerp(0.04, dye, metal);
                return dye * (1 - metal);
            }

            if (equipment.x == LegacyCompatibility) {
                dye *= diffuse2;
                spec.rgb *= mask2;
            } else {
                dye *= mask2.b;
                spec.rgb *= mask2.g;
                spec.a *= mask2.r;
            }
            if (equipment.y > 0) {
                dye *= i.vertexColor.g;
                spec.a *= i.vertexColor.b;
            }
            gloss = max(0.001, surface.x);
            reflection = spec.rgb * spec.a;
            return dye;
        }

        // Broaden the highlight across the strand while retaining the normal map's finer ridges.
        float strandHighlight(float3 n, float3 flow, float3 halfVector, float exponent) {
            halfVector *= rsqrt(max(1e-12, dot(halfVector, halfVector)));
            float along = dot(flow, halfVector);
            float across = saturate(dot(n, halfVector));
            float normalLobe = pow(across, exponent);
            float strandLobe = pow(saturate(1 - along * along), 0.5 * exponent) * pow(across, 0.12 * exponent);
            return lerp(normalLobe, strandLobe, 0.55 * saturate(dot(flow, flow)));
        }

        float3 shade(Surface i, int kind, float4 diffuse, float4 map) {
            float4 mask = maskMap.SampleBias(surfaceSampler, i.uv, hair.y);
            float3 albedo, reflection = 0;
            float exponent = 1;
            float3 detail = float3(0, 0, 1);
            float2 sphere = float2(-1, 0);
            float3 emission = 0;
            if (kind == Character)
                albedo = characterColor(i, diffuse.rgb, mask.rgb, map.a, reflection, exponent, detail, sphere, emission);
            else if (hair.x > 0) {
                float blend = saturate((normalMap.SampleBias(surfaceSampler, i.uv2, hair.y).b - 0.015) / 0.985);
                albedo = lerp(tint.rgb * tint.rgb, highlight.rgb * highlight.rgb, blend)
                    * (mask.a * mask.a) * i.vertexColor.rgb * (hairDiffuse.rgb * hairDiffuse.rgb) * 0.6;
            }
            else if (kind == Tattoo && layer.z > 0)
                albedo = lerp(i.vertexColor.rgb, tint.rgb * tint.rgb, map.b) * (highlight.rgb * highlight.rgb);
            else
                albedo = linearColor(saturate(baseColor(kind, i, diffuse, map, mask)));
            if (kind == Skin) {
                albedo = lerp(albedo, lip.rgb * lip.rgb, map.a * lip.a);
                if (paint.a > 0) {
                    float2 uv = i.uv2;
                    if (layer.y > 0) uv.x = 1 - uv.x;
                    float coverage = maskMap.Sample(decalSampler, uv).r;
                    if (all(uv >= 0) && all(uv <= 1))
                        albedo = lerp(albedo, paint.rgb * paint.rgb, coverage * paint.a);
                }
            }
            float3 view = normalize(eyeAndScale.xyz - i.world);
            float3 n = normalize(i.normal);
            if (dot(n, view) < 0) n = -n;
            float3 dx = ddx(i.world), dy = ddy(i.world);
            float2 du = ddx(i.uv), dv = ddy(i.uv);
            float det = du.x * dv.y - du.y * dv.x;
            float3 direction = 0;
            if (flags.w > 0 && kind != Tattoo && abs(det) > 1e-12) {
                float3 t = (dx * dv.y - dy * du.y) * sign(det);
                float3 b = (dy * du.x - dx * dv.x) * sign(det);
                t -= n * dot(n, t);
                t *= rsqrt(max(1e-20, dot(t, t)));
                b = cross(n, t) * sign(dot(cross(n, t), b));
                float2 xy = map.rg * 2 - 1;
                if (equipment.x > 0 || hair.x > 0 || kind == Reflection) {
                    float3 base = float3(xy, sqrt(max(0.000004, 1 - dot(xy, xy))));
                    if (equipment.x > 0) {
                        float3 raised = normalize(base) + float3(0, 0, 1);
                        float3 flipped = detail * float3(-1, -1, 1);
                        base = normalize(raised * dot(raised, flipped) / raised.z - flipped);
                        if (maps.x > 0) {
                            float2 flow = flowMap.Sample(surfaceSampler, i.uv).rg - 0.5;
                            direction = flow.x * t + flow.y * b + sqrt(max(1e-6, 0.25 - dot(flow, flow))) * n;
                        }
                    }
                    float scale = hair.x > 0 ? hairDiffuse.w : kind == Reflection ? 1 : equipment.z;
                    n = normalize(n * base.z + (t * base.x + b * base.y) * scale);
                }
                else {
                    xy *= kind == Skin ? 0.55 : 0.8;
                    n = normalize(n * sqrt(max(0.02, 1 - dot(xy, xy))) + t * xy.x + b * xy.y);
                }
            }
            float shadow = visibility(i.world, n, 0.00079);
            float keyDot = saturate(dot(n, key));
            if (kind == Skin) keyDot = saturate((dot(n, key) + 0.16) / 1.16);
            float3 ambient = 0.29 + lerp(float3(0.055, 0.045, 0.052), float3(0.20, 0.21, 0.25), n.y * 0.5 + 0.5);
            float3 light = ambient + float3(1, 0.94, 0.88) * 0.67 * keyDot * shadow
                + float3(0.72, 0.78, 1) * 0.21 * saturate(dot(n, fill))
                + 0.26 * saturate(dot(n, rim));
            if (kind == Reflection) {
                float3 image = abs(catchlightMap.SampleBias(decalSampler, viewUv(n), maps.w).rgb);
                float gloss = exp2(3 + 5 * (1 - mask.g));
                float spec = pow(saturate(dot(n, normalize(key + view))), gloss) * shadow;
                return image * image * light + mask.r * mask.r * (spec + mask.b * ambient);
            }
            if (equipment.x > 0) {
                float3 ray = reflect(-view, n);
                float3 reflected = float3(1, 0.94, 0.88) * pow(saturate(dot(ray, key)), exponent) * shadow
                    + float3(0.72, 0.78, 1) * 0.42 * pow(saturate(dot(ray, fill)), exponent)
                    + 0.58 * pow(saturate(dot(ray, rim)), exponent);
                if (maps.x > 0) {
                    direction -= n * dot(n, direction);
                    direction *= rsqrt(max(1e-12, dot(direction, direction)));
                    reflected = float3(1, 0.94, 0.88) * strandHighlight(n, direction, key + view, exponent) * shadow
                        + float3(0.72, 0.78, 1) * 0.42 * strandHighlight(n, direction, fill + view, exponent)
                        + 0.58 * strandHighlight(n, direction, rim + view, exponent);
                }
                float3 lit = albedo * light + reflection * (reflected + ambient * saturate(0.5 + 0.5 * ray.y));
                if (sphere.x >= 0 && sphere.y != 0) {
                    float3 sampleColor = sphereMap.SampleLevel(decalSampler, float3(viewUv(n), sphere.x), 0).rgb;
                    sampleColor *= sampleColor;
                    if (sphere.y > 0) lit += 0.8 * sphere.y * sampleColor;
                    else lit *= 1 - sphere.y * (sampleColor - 1);
                }
                return lit + emission;
            }
            float shininess = kind == Iris ? 100 : kind == Hair ? 45 : kind == Skin ? 28 : 22;
            float specular = kind == Iris ? 0.65 : kind == Hair ? 0.115 * mask.a : kind == Skin ? 0.034 : 0.018;
            if (layer.w > 0) {
                float2 skin = indexMap.Sample(surfaceSampler, i.uv).rg;
                shininess = exp2(3 + 5 * (1 - skin.g));
                specular = 0.12 * skin.r;
            }
            if (kind == Iris) shininess = exp2(3 + 5 * (1 - mask.g));
            if (kind == Hair && layer.z > 0) {
                shininess = exp2(3 + 5 * (1 - mask.g));
                specular *= mask.r * mask.r;
            }
            float gloss = pow(saturate(dot(n, normalize(key + view))), shininess) * specular * shadow;
            if (hair.x > 0) {
                float3 flow = i.hairFlow - n * dot(i.hairFlow, n);
                flow *= rsqrt(max(1e-12, dot(flow, flow)));
                shininess = exp2(3 + 5 * (1 - mask.g));
                gloss = 0.48 * mask.r * mask.r * (
                    strandHighlight(n, flow, key + view, shininess) * shadow
                    + 0.32 * strandHighlight(n, flow, fill + view, shininess)
                    + 0.38 * strandHighlight(n, flow, rim + view, shininess));
            }
            float edge = pow(1 - saturate(dot(n, view)), 3) * saturate(dot(n, rim));
            float3 result = albedo * light + gloss + edge * (kind == Hair ? 0.10 : 0.036);
            if (kind == Iris) {
                result += mask.r * irisEmission.rgb;
                if (irisEmission.w >= 0) {
                    float3 eyeLight = sphereMap.SampleLevel(decalSampler, float3(viewUv(n), irisEmission.w), 0).rgb;
                    result += eyeLight * eyeLight * (0.4 + 0.6 * mask.b);
                }
            }
            return result + emission;
        }

        void DepthPS(Surface i) {
            int kind = (int)flags.x;
            float4 normal = normalMap.SampleBias(surfaceSampler, i.uv, hair.y);
            float4 diffuse = diffuseMap.SampleBias(surfaceSampler, i.uv, kind == Iris ? -1.0 : 0);
            clip(opacity(kind, i, diffuse, normal, false) - 0.999);
        }

        float4 OpaquePS(Surface i) : SV_TARGET {
            int kind = (int)flags.x;
            float4 normal = normalMap.SampleBias(surfaceSampler, i.uv, hair.y);
            if (kind == EyeOcclusion) {
                float transmission = lerp(1, i.vertexColor.g, normal.a * i.vertexColor.a);
                return float4((transmission * transmission).xxx, 1);
            }
            float4 diffuse = diffuseMap.SampleBias(surfaceSampler, i.uv, kind == Iris ? -1.0 : 0);
            clip(opacity(kind, i, diffuse, normal, false) - 0.999);
            return float4(shade(i, kind, diffuse, normal), 1);
        }

        // Weighted order-independent transparency keeps overlapping layers independent of mesh order.
        struct Layers { float4 accumulation : SV_TARGET0; float transmission : SV_TARGET1; };
        Layers TransparentPS(Surface i) {
            int kind = (int)flags.x;
            float4 normal = normalMap.SampleBias(surfaceSampler, i.uv, hair.y);
            float4 diffuse = diffuseMap.SampleBias(surfaceSampler, i.uv, kind == Iris ? -1.0 : 0);
            float alpha = opacity(kind, i, diffuse, normal, false);
            if (alpha < 0.001 || alpha >= 0.999) discard;
            float depth = distance(i.world, eyeAndScale.xyz) / eyeAndScale.w;
            float weight = (0.05 + alpha * alpha * alpha) / (0.01 + depth * depth);
            Layers result;
            result.accumulation = float4(shade(i, kind, diffuse, normal), 1) * alpha * weight;
            result.transmission = alpha;
            return result;
        }

        struct Screen { float4 position : SV_POSITION; float2 clipXY : TEXCOORD0; };
        Screen FullScreenVS(uint id : SV_VertexID) {
            Screen s;
            s.clipXY = float2((id << 1) & 2, id & 2) * 2 - 1;
            s.position = float4(s.clipXY, 0, 1);
            return s;
        }
        float4 GroundPS(Screen s) : SV_TARGET {
            float3 background = linearColor(float3(37, 39, 45) / 255);
            float4 nearPoint = mul(float4(s.clipXY, 0, 1), inverseViewProjection);
            float3 ray = nearPoint.xyz / nearPoint.w - eyeAndScale.xyz;
            if (ray.y >= 0 || eyeAndScale.y <= groundAndDepth.y) return float4(background, 1);
            float3 pointOnFloor = eyeAndScale.xyz + ray * ((groundAndDepth.y - eyeAndScale.y) / ray.y);
            float fog = smoothstep(0.75, 4.5, distance(pointOnFloor, groundAndDepth.xyz) / eyeAndScale.w);
            if (fog >= 1) return float4(background, 1);
            float light = visibility(pointOnFloor, float3(0, 1, 0), 0.0018);
            float3 floorColor = linearColor(float3(52, 53, 61) / 255) * lerp(0.37, 1, light);
            return float4(lerp(floorColor, background, fog), 1);
        }

        Texture2DMS<float4, 4> solid : register(t5);
        Texture2DMS<float4, 4> layers : register(t6);
        Texture2DMS<float, 4> transmission : register(t7);
        float3 resolveSamples(int2 p) {
            float3 result = 0;
            [unroll] for (int k = 0; k < 4; k++) {
                float4 acc = layers.Load(p, k);
                result += lerp(acc.rgb / max(acc.a, 1e-6), solid.Load(p, k).rgb, transmission.Load(p, k));
            }
            return result;
        }
        float4 ResolvePS(Screen s) : SV_TARGET {
            int2 p = int2(s.position.xy) * int(resolveScale.x);
            float3 color = resolveSamples(p);
            if (resolveScale.x > 1) {
                color += resolveSamples(p + int2(1, 0)) + resolveSamples(p + int2(0, 1)) + resolveSamples(p + int2(1, 1));
                color *= 1.0 / 16;
            } else color *= 0.25;
            // Roll off bright highlights without compressing the display-referred background.
            float peak = max(color.r, max(color.g, color.b));
            if (peak > 0.8) color *= (1 - 0.04 / (peak - 0.6)) / peak;
            return float4(displayColor(color), 1);
        }
        """;
}
