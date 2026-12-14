// Önizleme için yazılımsal üçgen çizici (z-tamponu, perspektif doğru enterpolasyon, doku atlası, yarım küre ışık).
// gcc -O3 -march=native -ffast-math -shared -fPIC raster.c -o raster.so
#include <math.h>
#include <string.h>

static inline float clampf(float v, float a, float b) { return v < a ? a : (v > b ? b : v); }

static void sample_atlas(const unsigned char *atlas, int aw, int ah, int cells, float cx, float cy, float u, float v, float *out)
{
    if (!atlas || cx < 0) { out[0] = out[1] = out[2] = out[3] = 1.0f; return; }
    float fu = u - floorf(u), fv = v - floorf(v);
    fu = fu * 0.94f + 0.03f; fv = fv * 0.94f + 0.03f;
    float cs = 1.0f / (float)cells;
    float au = (cx + fu) * cs, av = (cy + fv) * cs;
    // Unity UV: v=0 alt satır. Atlas dizisi üstten alta saklı → satırı çevir
    float px = au * aw - 0.5f, py = (1.0f - av) * ah - 0.5f;
    int x0 = (int)floorf(px), y0 = (int)floorf(py);
    float tx = px - x0, ty = py - y0;
    float acc[4] = {0, 0, 0, 0};
    for (int dy = 0; dy < 2; dy++)
        for (int dx = 0; dx < 2; dx++)
        {
            int xx = x0 + dx, yy = y0 + dy;
            if (xx < 0) xx = 0; if (xx >= aw) xx = aw - 1;
            if (yy < 0) yy = 0; if (yy >= ah) yy = ah - 1;
            float w = (dx ? tx : 1 - tx) * (dy ? ty : 1 - ty);
            const unsigned char *p = atlas + (yy * aw + xx) * 4;
            for (int k = 0; k < 4; k++) acc[k] += w * p[k] / 255.0f;
        }
    // sRGB → doğrusal (renk kanalları)
    for (int k = 0; k < 3; k++) out[k] = acc[k] * acc[k] * (acc[k] * 0.305306011f + 0.682171111f) + acc[k] * 0.012522878f;
    out[3] = acc[3];
}

// mvp: satır öncelikli 4x4 (clip = mvp * [x y z 1])
void render(int W, int H, const float *mvp, const float *campos,
            int nv, const float *pos, const float *nrm, const float *col, const float *uv0, const float *uv1,
            int nt, const int *idx,
            const unsigned char *atlas, int aw, int ah, int cells,
            const float *light, const float *sun, const float *sky, const float *ground, float night,
            float *out, float *zbuf)
{
    for (int t = 0; t < nt; t++)
    {
        int ia = idx[t * 3], ib = idx[t * 3 + 1], ic = idx[t * 3 + 2];
        int ids[3] = {ia, ib, ic};
        float sx[3], sy[3], sz[3], iw[3];
        int behind = 0;
        for (int k = 0; k < 3; k++)
        {
            const float *p = pos + ids[k] * 3;
            float cx = mvp[0] * p[0] + mvp[1] * p[1] + mvp[2] * p[2] + mvp[3];
            float cy = mvp[4] * p[0] + mvp[5] * p[1] + mvp[6] * p[2] + mvp[7];
            float cz = mvp[8] * p[0] + mvp[9] * p[1] + mvp[10] * p[2] + mvp[11];
            float cw = mvp[12] * p[0] + mvp[13] * p[1] + mvp[14] * p[2] + mvp[15];
            if (cw < 0.05f) { behind = 1; break; }
            iw[k] = 1.0f / cw;
            sx[k] = (cx * iw[k] * 0.5f + 0.5f) * W;
            sy[k] = (1.0f - (cy * iw[k] * 0.5f + 0.5f)) * H;
            sz[k] = cz * iw[k];
        }
        if (behind) continue;
        float area = (sx[1] - sx[0]) * (sy[2] - sy[0]) - (sx[2] - sx[0]) * (sy[1] - sy[0]);
        if (area <= 0) continue;   // arka yüz (Unity: saat yönü ön yüz; y-aşağı koordinatta pozitif alan)
        int minx = (int)fmaxf(0, floorf(fminf(sx[0], fminf(sx[1], sx[2]))));
        int maxx = (int)fminf(W - 1, ceilf(fmaxf(sx[0], fmaxf(sx[1], sx[2]))));
        int miny = (int)fmaxf(0, floorf(fminf(sy[0], fminf(sy[1], sy[2]))));
        int maxy = (int)fminf(H - 1, ceilf(fmaxf(sy[0], fmaxf(sy[1], sy[2]))));
        if (minx > maxx || miny > maxy) continue;
        float inv_area = 1.0f / area;
        for (int y = miny; y <= maxy; y++)
            for (int x = minx; x <= maxx; x++)
            {
                float px = x + 0.5f, py = y + 0.5f;
                float w0 = ((sx[1] - px) * (sy[2] - py) - (sx[2] - px) * (sy[1] - py)) * inv_area;
                float w1 = ((sx[2] - px) * (sy[0] - py) - (sx[0] - px) * (sy[2] - py)) * inv_area;
                float w2 = 1.0f - w0 - w1;
                if (w0 < 0 || w1 < 0 || w2 < 0) continue;
                float z = w0 * sz[0] + w1 * sz[1] + w2 * sz[2];
                int o = y * W + x;
                if (z >= zbuf[o]) continue;
                zbuf[o] = z;
                // perspektif doğru ağırlıklar
                float q0 = w0 * iw[0], q1 = w1 * iw[1], q2 = w2 * iw[2];
                float qs = 1.0f / (q0 + q1 + q2);
                q0 *= qs; q1 *= qs; q2 *= qs;
                float n[3], c[4], u[2], c1[4], wp[3];
                for (int k = 0; k < 3; k++) n[k] = q0 * nrm[ia * 3 + k] + q1 * nrm[ib * 3 + k] + q2 * nrm[ic * 3 + k];
                for (int k = 0; k < 3; k++) wp[k] = q0 * pos[ia * 3 + k] + q1 * pos[ib * 3 + k] + q2 * pos[ic * 3 + k];
                for (int k = 0; k < 4; k++) c[k] = q0 * col[ia * 4 + k] + q1 * col[ib * 4 + k] + q2 * col[ic * 4 + k];
                for (int k = 0; k < 2; k++) u[k] = uv0 ? q0 * uv0[ia * 2 + k] + q1 * uv0[ib * 2 + k] + q2 * uv0[ic * 2 + k] : 0;
                for (int k = 0; k < 4; k++) c1[k] = uv1 ? uv1[ia * 4 + k] : -1;   // hücre üçgen başına sabit
                float nl = sqrtf(n[0] * n[0] + n[1] * n[1] + n[2] * n[2]) + 1e-6f;
                n[0] /= nl; n[1] /= nl; n[2] /= nl;
                float tex[4];
                sample_atlas(atlas, aw, ah, cells, uv1 ? c1[0] : -1, uv1 ? c1[1] : 0, u[0], u[1], tex);
                float alb[3];
                for (int k = 0; k < 3; k++)
                {
                    float lc = c[k] * c[k] * (c[k] * 0.305306011f + 0.682171111f) + c[k] * 0.012522878f;
                    alb[k] = tex[k] * lc;
                }
                float window = tex[3] < 0.5f ? 1.0f - tex[3] * 2.0f : 0.0f;
                float ndl = n[0] * light[0] + n[1] * light[1] + n[2] * light[2];
                float wrap = clampf((ndl + 0.2f) / 1.2f, 0, 1);
                float ht = clampf(n[1] * 0.5f + 0.5f, 0, 1);
                float gloss = uv1 ? clampf(c1[3], 0, 1) : 0;
                float spec = fmaxf(gloss * 0.9f, window * 0.45f);
                float vd[3] = {campos[0] - wp[0], campos[1] - wp[1], campos[2] - wp[2]};
                float vl = sqrtf(vd[0] * vd[0] + vd[1] * vd[1] + vd[2] * vd[2]) + 1e-6f;
                vd[0] /= vl; vd[1] /= vl; vd[2] /= vl;
                float hv[3] = {light[0] + vd[0], light[1] + vd[1], light[2] + vd[2]};
                float hl = sqrtf(hv[0] * hv[0] + hv[1] * hv[1] + hv[2] * hv[2]) + 1e-6f;
                float ndh = clampf((n[0] * hv[0] + n[1] * hv[1] + n[2] * hv[2]) / hl, 0, 1);
                float sp = spec > 0.001f ? powf(ndh, exp2f(10 * (0.55f + gloss * 0.35f) + 1)) * spec * clampf(ndl * 4, 0, 1) : 0;
                float fres = powf(1 - clampf(n[0] * vd[0] + n[1] * vd[1] + n[2] * vd[2], 0, 1), 4) * spec;
                for (int k = 0; k < 3; k++)
                {
                    float amb = ground[k] + (sky[k] - ground[k]) * ht;
                    float v = alb[k] * (sun[k] * wrap + amb) + sun[k] * sp + sky[k] * fres * 0.6f;
                    v += alb[k] * c[3] * (0.35f + night * 3.0f);
                    v += night * window * (k == 0 ? 1.0f : (k == 1 ? 0.72f : 0.4f)) * 1.2f * ((((int)(floorf(u[0]) * 7 + floorf(u[1]) * 13)) & 3) != 0);
                    out[o * 3 + k] = v;
                }
            }
    }
}
