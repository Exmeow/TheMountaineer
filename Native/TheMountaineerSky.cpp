#include <windows.h>
#include <d3d11.h>
#include <d3d11_1.h>
#include <wrl/client.h>
#include <algorithm>
#include <cstring>
#include <memory>
#include <mutex>
#include <new>
#include <cstdio>
#include <vector>
#include "CloudNoiseLut.h"
#include "tm_atmosphere.h"
#include "tm_cloud_lut.h"
#include "tm_rift_resolve.h"
#include "tm_resolve_raw.h"
#include "tm_vs.h"
#include "tm_sky.h"
#include "tm_rift.h"
#include "tm_sunmask.h"
#include "tm_sunscatter.h"
#include "tm_suncomp.h"
#include "tm_riftlightmask.h"
#include "tm_riftlightblur.h"
#include "tm_riftlightcomp.h"
#include "tm_emp.h"
#include "tm_emp_surface.h"
#include "tm_warp.h"
#include "tm_present.h"
#include "tm_present_vs.h"
#include "tm_catalogue.h"
#include "tm_cargo.h"
#include "tm_starlight.h"

using Microsoft::WRL::ComPtr;

struct SkyFrame {
    float sunX, sunY, aspect, time;
    float atmAlt, atmDensity, cloudFactor, cloudBase;
    float rain, camCloudKm, camPitch, cloudSeaFactor;
    float camX, camY, viewW, viewH;
    float riftSeed, riftDensity, riftCrack, spaceOpenBias;
    float pixelate, cloudWindX, cloudWindY, riftLightSpread;
    float spaceOpenSlope, storm, rainScroll, belowStorm;
    float farFlashAX, farFlashAY, farFlashARadius, farFlashAIntensity;
    float farFlashBX, farFlashBY, farFlashBRadius, farFlashBIntensity;
    float nearFlashX, nearFlashY, nearFlashRadius, nearFlashIntensity;
    float sunScreenX, sunScreenY, seaElevation, peak;
    float empAltitudeKm, empPhase, empStrength, empVisibility;
    float warpTime, starX, starY, warpActive;
};
static_assert(sizeof(SkyFrame) == 208);

struct SunFrame {
    float sunX, sunY, aspect, radius;
    float r, g, b, strength;
    float reach, debug;
    int   samples, flipped;
    int   cropX, cropY, cropW, cropH;
    float gridW, gridH, camX, camY;
    float viewW, viewH, riftSeed, riftDensity;
    float riftCrack, spaceOpenBias, spaceOpenSlope, peak;
};
static_assert(sizeof(SunFrame) == 112);

struct RiftLightFrame {
    float r, g, b, riftStrength;
    float ambientStrength, invHdrScale, blurStepX, blurStepY;
    int   flipped;
    float debugMode, lightningRiftStrength, lightningAmbientStrength;
};
static_assert(sizeof(RiftLightFrame) == 48);

struct EmpFrame {
    float age, strength, exposure, buildup;
    float interference, time, surfacePhase, surfaceStrength;
    float camX, camY, viewW, viewH;
    float ySign, blurOnly, bulletTimeAmount, bulletTimePhase;
    float warpTime, starX, starY, warpActive;
    float cargoX, cargoY, aspect, pixelPerfect;
};
static_assert(sizeof(EmpFrame) == 96);

struct EmpConstants {
    EmpFrame frame;
    float origins[64][2];
    float gridW, gridH, zoom, reserved;
};
static_assert(sizeof(EmpConstants) == 96 + 33 * 16);

namespace {
volatile LONG skyStatus = 0, sunStatus = 0, riftLightStatus = 0, skyStage = 0, textureFormat = 0;
volatile LONG empStatus = 0;

struct PeakWall {
    UINT width, height;
    std::vector<uint8_t> thresholds;
};
std::mutex peakWallMutex;
std::shared_ptr<const PeakWall> stagedPeakWall;

struct SkyPacket {
    ComPtr<ID3D11Texture2D> compositeRt;
    ComPtr<ID3D11Texture2D> rainTex;
    SkyFrame frame;
};

struct SunPacket {
    ComPtr<ID3D11Texture2D> terrainTex;
    SunFrame frame;
};

struct EmpPacket {
    ComPtr<ID3D11Texture2D> scene, target, terrain;
    EmpFrame frame;
};
struct Image {
    ComPtr<ID3D11Texture2D> tex;
    ComPtr<ID3D11ShaderResourceView> srv;
    ComPtr<ID3D11RenderTargetView> rtv;
    UINT w = 0, h = 0;
    DXGI_FORMAT format = DXGI_FORMAT_UNKNOWN;

    HRESULT Make(ID3D11Device* d, UINT width, UINT height, DXGI_FORMAT f, bool target) {
        if (srv && w == width && h == height && f == format) return S_OK;
        *this = {};
        D3D11_TEXTURE2D_DESC desc{
            width, height, 1, 1, f, {1, 0}, D3D11_USAGE_DEFAULT,
            UINT(D3D11_BIND_SHADER_RESOURCE | (target ? D3D11_BIND_RENDER_TARGET : 0)), 0, 0
        };
        HRESULT hr = d->CreateTexture2D(&desc, nullptr, &tex);
        if (FAILED(hr)) return hr;
        hr = d->CreateShaderResourceView(tex.Get(), nullptr, &srv);
        if (FAILED(hr)) return hr;
        if (target) {
            hr = d->CreateRenderTargetView(tex.Get(), nullptr, &rtv);
            if (FAILED(hr)) return hr;
        }
        w = width; h = height; format = f;
        return S_OK;
    }
};


DXGI_FORMAT TypedFormat(DXGI_FORMAT f) {
    switch (f) {
        case DXGI_FORMAT_R16G16B16A16_TYPELESS: return DXGI_FORMAT_R16G16B16A16_FLOAT;
        case DXGI_FORMAT_R8G8B8A8_TYPELESS: return DXGI_FORMAT_R8G8B8A8_UNORM;
        case DXGI_FORMAT_R8_TYPELESS: return DXGI_FORMAT_R8_UNORM;
        case DXGI_FORMAT_B8G8R8A8_TYPELESS: return DXGI_FORMAT_B8G8R8A8_UNORM;
        case DXGI_FORMAT_BC1_TYPELESS: return DXGI_FORMAT_BC1_UNORM;
        case DXGI_FORMAT_BC2_TYPELESS: return DXGI_FORMAT_BC2_UNORM;
        case DXGI_FORMAT_BC3_TYPELESS: return DXGI_FORMAT_BC3_UNORM;
        case DXGI_FORMAT_BC7_TYPELESS: return DXGI_FORMAT_BC7_UNORM;
        default: return f;
    }
}
struct StateGuard {
    ID3D11DeviceContext* ctx = nullptr;
    ComPtr<ID3D11DeviceContext1> ctx1;

    ComPtr<ID3D11RenderTargetView> rtvs[D3D11_SIMULTANEOUS_RENDER_TARGET_COUNT];
    ComPtr<ID3D11DepthStencilView> dsv;
    ComPtr<ID3D11BlendState> blend;
    FLOAT blendFactor[4]{};
    UINT sampleMask = ~0u;
    ComPtr<ID3D11DepthStencilState> dss;
    UINT stencilRef = 0;

    ComPtr<ID3D11RasterizerState> raster;
    D3D11_VIEWPORT viewports[D3D11_VIEWPORT_AND_SCISSORRECT_OBJECT_COUNT_PER_PIPELINE]{};
    UINT numViewports = D3D11_VIEWPORT_AND_SCISSORRECT_OBJECT_COUNT_PER_PIPELINE;
    D3D11_RECT scissors[D3D11_VIEWPORT_AND_SCISSORRECT_OBJECT_COUNT_PER_PIPELINE]{};
    UINT numScissors = D3D11_VIEWPORT_AND_SCISSORRECT_OBJECT_COUNT_PER_PIPELINE;

    D3D11_PRIMITIVE_TOPOLOGY topology = D3D11_PRIMITIVE_TOPOLOGY_UNDEFINED;
    ComPtr<ID3D11InputLayout> inputLayout;
    ComPtr<ID3D11Buffer> vb;
    UINT vbStride = 0, vbOffset = 0;
    ComPtr<ID3D11Buffer> ib;
    DXGI_FORMAT ibFormat = DXGI_FORMAT_UNKNOWN;
    UINT ibOffset = 0;

    ComPtr<ID3D11VertexShader> vs;
    ComPtr<ID3D11PixelShader> ps;
    ComPtr<ID3D11GeometryShader> gs;
    ComPtr<ID3D11HullShader> hs;
    ComPtr<ID3D11DomainShader> ds;

    ComPtr<ID3D11Buffer> vsCb;
    ComPtr<ID3D11Buffer> psCb;
    UINT vsCbFirst = 0, vsCbCount = 0;
    UINT psCbFirst = 0, psCbCount = 0;
    ComPtr<ID3D11ShaderResourceView> psSrvs[4];
    ComPtr<ID3D11SamplerState> psSams[4];

    explicit StateGuard(ID3D11DeviceContext* c) : ctx(c) {
        if (!ctx) return;
        ctx->QueryInterface(IID_PPV_ARGS(&ctx1));
        ID3D11RenderTargetView* rawRtvs[D3D11_SIMULTANEOUS_RENDER_TARGET_COUNT]{};
        ctx->OMGetRenderTargets(D3D11_SIMULTANEOUS_RENDER_TARGET_COUNT, rawRtvs, &dsv);
        for (UINT i = 0; i < D3D11_SIMULTANEOUS_RENDER_TARGET_COUNT; ++i) rtvs[i].Attach(rawRtvs[i]);
        ctx->OMGetBlendState(&blend, blendFactor, &sampleMask);
        ctx->OMGetDepthStencilState(&dss, &stencilRef);

        ctx->RSGetState(&raster);
        ctx->RSGetViewports(&numViewports, viewports);
        ctx->RSGetScissorRects(&numScissors, scissors);

        ctx->IAGetPrimitiveTopology(&topology);
        ctx->IAGetInputLayout(&inputLayout);
        ctx->IAGetVertexBuffers(0, 1, &vb, &vbStride, &vbOffset);
        ctx->IAGetIndexBuffer(&ib, &ibFormat, &ibOffset);

        ctx->VSGetShader(&vs, nullptr, nullptr);
        ctx->PSGetShader(&ps, nullptr, nullptr);
        ctx->GSGetShader(&gs, nullptr, nullptr);
        ctx->HSGetShader(&hs, nullptr, nullptr);
        ctx->DSGetShader(&ds, nullptr, nullptr);

        if (ctx1) {
            ID3D11Buffer* rawVsCb = nullptr;
            ctx1->VSGetConstantBuffers1(0, 1, &rawVsCb, &vsCbFirst, &vsCbCount);
            vsCb.Attach(rawVsCb);
            ID3D11Buffer* rawPsCb = nullptr;
            ctx1->PSGetConstantBuffers1(0, 1, &rawPsCb, &psCbFirst, &psCbCount);
            psCb.Attach(rawPsCb);
        } else {
            ctx->VSGetConstantBuffers(0, 1, &vsCb);
            ctx->PSGetConstantBuffers(0, 1, &psCb);
        }
        ID3D11ShaderResourceView* rawSrvs[4]{};
        ctx->PSGetShaderResources(0, 4, rawSrvs);
        for (UINT i = 0; i < 4; ++i) psSrvs[i].Attach(rawSrvs[i]);
        ID3D11SamplerState* rawSams[4]{};
        ctx->PSGetSamplers(0, 4, rawSams);
        for (UINT i = 0; i < 4; ++i) psSams[i].Attach(rawSams[i]);
    }

    ~StateGuard() {
        if (!ctx) return;
        ID3D11ShaderResourceView* nullSrvs[4]{};
        ctx->PSSetShaderResources(0, 4, nullSrvs);
        ctx->OMSetRenderTargets(0, nullptr, nullptr);

        ID3D11RenderTargetView* rawRtvs[D3D11_SIMULTANEOUS_RENDER_TARGET_COUNT]{};
        for (UINT i = 0; i < D3D11_SIMULTANEOUS_RENDER_TARGET_COUNT; ++i) rawRtvs[i] = rtvs[i].Get();
        ctx->OMSetRenderTargets(D3D11_SIMULTANEOUS_RENDER_TARGET_COUNT, rawRtvs, dsv.Get());
        ctx->OMSetBlendState(blend.Get(), blendFactor, sampleMask);
        ctx->OMSetDepthStencilState(dss.Get(), stencilRef);

        ctx->RSSetState(raster.Get());
        ctx->RSSetViewports(numViewports, numViewports ? viewports : nullptr);
        ctx->RSSetScissorRects(numScissors, numScissors ? scissors : nullptr);

        ctx->IASetPrimitiveTopology(topology);
        ctx->IASetInputLayout(inputLayout.Get());
        ID3D11Buffer* rawVb = vb.Get();
        ctx->IASetVertexBuffers(0, 1, &rawVb, &vbStride, &vbOffset);
        ctx->IASetIndexBuffer(ib.Get(), ibFormat, ibOffset);

        ctx->VSSetShader(vs.Get(), nullptr, 0);
        ctx->PSSetShader(ps.Get(), nullptr, 0);
        ctx->GSSetShader(gs.Get(), nullptr, 0);
        ctx->HSSetShader(hs.Get(), nullptr, 0);
        ctx->DSSetShader(ds.Get(), nullptr, 0);

        ID3D11Buffer* rawVsCb = vsCb.Get();
        if (ctx1)
            ctx1->VSSetConstantBuffers1(0, 1, &rawVsCb, rawVsCb ? &vsCbFirst : nullptr, rawVsCb ? &vsCbCount : nullptr);
        else
            ctx->VSSetConstantBuffers(0, 1, &rawVsCb);
        ID3D11Buffer* rawPsCb = psCb.Get();
        if (ctx1)
            ctx1->PSSetConstantBuffers1(0, 1, &rawPsCb, rawPsCb ? &psCbFirst : nullptr, rawPsCb ? &psCbCount : nullptr);
        else
            ctx->PSSetConstantBuffers(0, 1, &rawPsCb);
        ID3D11ShaderResourceView* rawSrvs[4]{};
        for (UINT i = 0; i < 4; ++i) rawSrvs[i] = psSrvs[i].Get();
        ctx->PSSetShaderResources(0, 4, rawSrvs);
        ID3D11SamplerState* rawSams[4]{ psSams[0].Get(), psSams[1].Get(), psSams[2].Get(), psSams[3].Get() };
        ctx->PSSetSamplers(0, 4, rawSams);
    }

    StateGuard(const StateGuard&) = delete;
    StateGuard& operator=(const StateGuard&) = delete;
};

HRESULT BuildCloudNoiseLut(ID3D11Device* d, ComPtr<ID3D11Texture2D>& cloudNoiseTex,
                          ComPtr<ID3D11ShaderResourceView>& cloudNoiseSrv) {
    constexpr UINT kSize = 512u;
    constexpr UINT kMips = 10u;
    std::vector<std::vector<float>> fMips(kMips);
    std::vector<std::vector<uint16_t>> uMips(kMips);
    fMips[0].resize(size_t(kSize) * kSize * 4u);

    const float invSize = 1.0f / float(kSize);
    for (UINT y = 0; y < kSize; ++y) {
        const float v = (float(y) + 0.5f) * invSize;
        for (UINT x = 0; x < kSize; ++x) {
            const float u = (float(x) + 0.5f) * invSize;
            float r = TmCloudLut::Fbm(u, v, 0.0f, 0.0f);
            float g = TmCloudLut::Fbm(u, v, 8.3f, 3.1f);
            float b = TmCloudLut::Noise(u, v, 32, 0, 0.0f, 0.0f);
            float a = 1.0f;
            const size_t idx = (size_t(y) * kSize + x) * 4u;
            fMips[0][idx + 0u] = std::clamp(r, 0.0f, 1.0f);
            fMips[0][idx + 1u] = std::clamp(g, 0.0f, 1.0f);
            fMips[0][idx + 2u] = std::clamp(b, 0.0f, 1.0f);
            fMips[0][idx + 3u] = std::clamp(a, 0.0f, 1.0f);
        }
    }

    D3D11_SUBRESOURCE_DATA init[kMips]{};
    for (UINT mip = 0; mip < kMips; ++mip) {
        const UINT mw = kSize >> mip;
        if (mip > 0) {
            const UINT pw = mw * 2u;
            const auto& prev = fMips[mip - 1u];
            auto& cur = fMips[mip];
            cur.resize(size_t(mw) * mw * 4u);
            for (UINT y = 0; y < mw; ++y) {
                for (UINT x = 0; x < mw; ++x) {
                    const size_t dst = (size_t(y) * mw + x) * 4u;
                    const size_t s00 = (size_t(y * 2u) * pw + x * 2u) * 4u;
                    const size_t s10 = s00 + 4u;
                    const size_t s01 = (size_t(y * 2u + 1u) * pw + x * 2u) * 4u;
                    const size_t s11 = s01 + 4u;
                    for (UINT c = 0; c < 4u; ++c) {
                        cur[dst + c] = 0.25f * (prev[s00 + c] + prev[s10 + c] + prev[s01 + c] + prev[s11 + c]);
                    }
                }
            }
        }
        auto& dstU = uMips[mip];
        dstU.resize(fMips[mip].size());
        for (size_t i = 0; i < dstU.size(); ++i) {
            dstU[i] = static_cast<uint16_t>(std::clamp(fMips[mip][i], 0.0f, 1.0f) * 65535.0f + 0.5f);
        }
        init[mip].pSysMem = dstU.data();
        init[mip].SysMemPitch = mw * 8u;
        init[mip].SysMemSlicePitch = mw * mw * 8u;
    }

    D3D11_TEXTURE2D_DESC td{
        kSize, kSize, kMips, 1, DXGI_FORMAT_R16G16B16A16_UNORM, {1, 0},
        D3D11_USAGE_IMMUTABLE, D3D11_BIND_SHADER_RESOURCE, 0, 0
    };
    HRESULT hr = d->CreateTexture2D(&td, init, cloudNoiseTex.ReleaseAndGetAddressOf());
    if (FAILED(hr)) return hr;
    D3D11_SHADER_RESOURCE_VIEW_DESC sd{};
    sd.Format = td.Format;
    sd.ViewDimension = D3D11_SRV_DIMENSION_TEXTURE2D;
    sd.Texture2D.MipLevels = kMips;
    return d->CreateShaderResourceView(cloudNoiseTex.Get(), &sd, cloudNoiseSrv.ReleaseAndGetAddressOf());
}
struct Gpu {
    ComPtr<ID3D11Device> device;
    ComPtr<ID3D11DeviceContext> ctx;

    ComPtr<ID3D11VertexShader> vs;
    ComPtr<ID3D11PixelShader> skyPs, riftPs, sunMaskPs, sunScatterPs, sunCompPs;
    ComPtr<ID3D11PixelShader> atmospherePs, cloudLutPs, riftResolvePs, resolveRawPs;
    ComPtr<ID3D11PixelShader> riftLightMaskPs, riftLightBlurPs, riftLightCompPs;
    ComPtr<ID3D11PixelShader> empPs, empSurfacePs;
    ComPtr<ID3D11PixelShader> warpPs, presentPs;
    Image warpScene;
    ComPtr<ID3D11VertexShader> catalogueVs, cargoVs;
    EmpConstants cargo{};
    int cargoTick = -1;
    ComPtr<ID3D11VertexShader> presentVs;
    ComPtr<ID3D11Buffer> starIndices;
    UINT starCount = 0, starWidth = 0;
    int originX = 0, originY = 0;
    ComPtr<ID3D11PixelShader> starlightPs;
    Image starField;
    ComPtr<ID3D11RasterizerState> raster;
    ComPtr<ID3D11DepthStencilState> noDepth;
    ComPtr<ID3D11BlendState> replaceRgba, replaceRgb, addRgb;
    ComPtr<ID3D11SamplerState> linearClamp, linearMirror, pointClamp, linearWrap;
    ComPtr<ID3D11Buffer> skyCb, sunCb, riftLightCb, empCb;
    bool ready = false;

    Image skyRaw, atmosphereRaw, cloudRaw, sunMask, sunLight, riftLightCore, riftLightHalo, riftLightTmp;
    ComPtr<ID3D11ShaderResourceView> empSceneSrv, empTerrainSrv;
    ComPtr<ID3D11RenderTargetView> empRtv, empSceneRtv;
    ComPtr<ID3D11Texture2D> blackTex, cloudNoiseTex;
    ComPtr<ID3D11ShaderResourceView> blackSrv, cloudNoiseSrv;
    ComPtr<ID3D11ShaderResourceView> peakWallSrv;
    std::shared_ptr<const PeakWall> uploadedPeakWall;

    ComPtr<ID3D11RenderTargetView> compositeRtv;
    ComPtr<ID3D11ShaderResourceView> rainSrv, terrainSrv;
    HRESULT Init(ID3D11Texture2D* anchor) {
        ComPtr<ID3D11Device> d;
        anchor->GetDevice(&d);
        if (!d) return E_FAIL;
        if (device.Get() == d.Get() && ready) return S_OK;

        *this = {};
        device = d;
        d->GetImmediateContext(&ctx);
        if (!ctx) return E_FAIL;

        HRESULT hr = d->CreateVertexShader(tmVs, sizeof(tmVs), nullptr, &vs);
        if (FAILED(hr)) return hr;
#ifdef TM_SKY_EXPERIMENT
        hr = d->CreatePixelShader(tmSkyPs, sizeof(tmSkyPs), nullptr, &skyPs);
        if (FAILED(hr)) return hr;
        hr = d->CreatePixelShader(tmRiftPs, sizeof(tmRiftPs), nullptr, &riftPs);
        if (FAILED(hr)) return hr;
#endif
        hr = d->CreatePixelShader(tmSunMaskPs, sizeof(tmSunMaskPs), nullptr, &sunMaskPs);
        if (FAILED(hr)) return hr;
        hr = d->CreatePixelShader(tmSunScatterPs, sizeof(tmSunScatterPs), nullptr, &sunScatterPs);
        if (FAILED(hr)) return hr;
        hr = d->CreatePixelShader(tmSunCompPs, sizeof(tmSunCompPs), nullptr, &sunCompPs);
        if (FAILED(hr)) return hr;
        hr = d->CreatePixelShader(tmRiftLightMaskPs, sizeof(tmRiftLightMaskPs), nullptr, &riftLightMaskPs);
        if (FAILED(hr)) return hr;
        hr = d->CreatePixelShader(tmRiftLightBlurPs, sizeof(tmRiftLightBlurPs), nullptr, &riftLightBlurPs);
        if (FAILED(hr)) return hr;
        hr = d->CreatePixelShader(tmRiftLightCompPs, sizeof(tmRiftLightCompPs), nullptr, &riftLightCompPs);
        if (FAILED(hr)) return hr;

        hr = d->CreateVertexShader(tmCargoVs, sizeof(tmCargoVs), nullptr, &cargoVs);
        if (FAILED(hr)) return hr;
        hr = d->CreateVertexShader(tmCatalogueVs, sizeof(tmCatalogueVs), nullptr, &catalogueVs);
        if (FAILED(hr)) return hr;
        hr = d->CreatePixelShader(tmStarlightPs, sizeof(tmStarlightPs), nullptr, &starlightPs);
        if (FAILED(hr)) return hr;
        hr = d->CreatePixelShader(tmWarpPs, sizeof(tmWarpPs), nullptr, &warpPs);
        if (FAILED(hr)) return hr;
        hr = d->CreateVertexShader(tmPresentVs, sizeof(tmPresentVs), nullptr, &presentVs);
        if (FAILED(hr)) return hr;
        hr = d->CreatePixelShader(tmPresentPs, sizeof(tmPresentPs), nullptr, &presentPs);
        if (FAILED(hr)) return hr;
        hr = d->CreatePixelShader(tmEmpPs, sizeof(tmEmpPs), nullptr, &empPs);
        if (FAILED(hr)) return hr;
        hr = d->CreatePixelShader(tmEmpSurfacePs, sizeof(tmEmpSurfacePs), nullptr, &empSurfacePs);
        if (FAILED(hr)) return hr;
        hr = d->CreatePixelShader(tmAtmospherePs, sizeof(tmAtmospherePs), nullptr, &atmospherePs);
        if (FAILED(hr)) return hr;
        hr = d->CreatePixelShader(tmCloudLutPs, sizeof(tmCloudLutPs), nullptr, &cloudLutPs);
        if (FAILED(hr)) return hr;
        hr = d->CreatePixelShader(tmRiftResolvePs, sizeof(tmRiftResolvePs), nullptr, &riftResolvePs);
        if (FAILED(hr)) return hr;
        hr = d->CreatePixelShader(tmResolveRawPs, sizeof(tmResolveRawPs), nullptr, &resolveRawPs);
        if (FAILED(hr)) return hr;
        D3D11_RASTERIZER_DESC rd{};
        rd.FillMode = D3D11_FILL_SOLID;
        rd.CullMode = D3D11_CULL_NONE;
        rd.DepthClipEnable = TRUE;
        rd.ScissorEnable = FALSE;
        hr = d->CreateRasterizerState(&rd, &raster);
        if (FAILED(hr)) return hr;

        D3D11_DEPTH_STENCIL_DESC dsd{};
        dsd.DepthEnable = FALSE;
        dsd.DepthWriteMask = D3D11_DEPTH_WRITE_MASK_ZERO;
        dsd.DepthFunc = D3D11_COMPARISON_ALWAYS;
        dsd.StencilEnable = FALSE;
        hr = d->CreateDepthStencilState(&dsd, &noDepth);
        if (FAILED(hr)) return hr;

        D3D11_BLEND_DESC bd{};
        bd.RenderTarget[0] = {
            FALSE, D3D11_BLEND_ONE, D3D11_BLEND_ZERO, D3D11_BLEND_OP_ADD,
            D3D11_BLEND_ONE, D3D11_BLEND_ZERO, D3D11_BLEND_OP_ADD,
            D3D11_COLOR_WRITE_ENABLE_ALL
        };
        hr = d->CreateBlendState(&bd, &replaceRgba);
        if (FAILED(hr)) return hr;

        const UINT8 rgb = D3D11_COLOR_WRITE_ENABLE_RED | D3D11_COLOR_WRITE_ENABLE_GREEN | D3D11_COLOR_WRITE_ENABLE_BLUE;
        bd.RenderTarget[0].RenderTargetWriteMask = rgb;
        hr = d->CreateBlendState(&bd, &replaceRgb);
        if (FAILED(hr)) return hr;

        bd.RenderTarget[0].BlendEnable = TRUE;
        bd.RenderTarget[0].DestBlend = D3D11_BLEND_ONE;
        hr = d->CreateBlendState(&bd, &addRgb);
        if (FAILED(hr)) return hr;

        D3D11_SAMPLER_DESC sd{};
        sd.Filter = D3D11_FILTER_MIN_MAG_LINEAR_MIP_POINT;
        sd.AddressU = sd.AddressV = sd.AddressW = D3D11_TEXTURE_ADDRESS_CLAMP;
        sd.MaxAnisotropy = 1;
        sd.ComparisonFunc = D3D11_COMPARISON_NEVER;
        sd.MaxLOD = D3D11_FLOAT32_MAX;
        hr = d->CreateSamplerState(&sd, &linearClamp);
        if (FAILED(hr)) return hr;

        sd.AddressU = sd.AddressV = sd.AddressW = D3D11_TEXTURE_ADDRESS_MIRROR;
        hr = d->CreateSamplerState(&sd, &linearMirror);
        if (FAILED(hr)) return hr;

        sd.Filter = D3D11_FILTER_MIN_MAG_MIP_POINT;
        sd.AddressU = sd.AddressV = sd.AddressW = D3D11_TEXTURE_ADDRESS_CLAMP;
        hr = d->CreateSamplerState(&sd, &pointClamp);
        if (FAILED(hr)) return hr;

        sd.Filter = D3D11_FILTER_MIN_MAG_MIP_LINEAR;
        sd.AddressU = sd.AddressV = sd.AddressW = D3D11_TEXTURE_ADDRESS_WRAP;
        hr = d->CreateSamplerState(&sd, &linearWrap);
        if (FAILED(hr)) return hr;
        D3D11_BUFFER_DESC cbd{ sizeof(SkyFrame), D3D11_USAGE_DYNAMIC, D3D11_BIND_CONSTANT_BUFFER, D3D11_CPU_ACCESS_WRITE, 0, 0 };
        hr = d->CreateBuffer(&cbd, nullptr, &skyCb);
        if (FAILED(hr)) return hr;
        cbd.ByteWidth = sizeof(SunFrame);
        hr = d->CreateBuffer(&cbd, nullptr, &sunCb);
        if (FAILED(hr)) return hr;
        cbd.ByteWidth = sizeof(RiftLightFrame);
        hr = d->CreateBuffer(&cbd, nullptr, &riftLightCb);
        if (FAILED(hr)) return hr;

        cbd.ByteWidth = sizeof(EmpConstants);
        hr = d->CreateBuffer(&cbd, nullptr, &empCb);
        if (FAILED(hr)) return hr;
        UINT32 zero = 0;
        D3D11_TEXTURE2D_DESC td{ 1, 1, 1, 1, DXGI_FORMAT_R8G8B8A8_UNORM, {1, 0}, D3D11_USAGE_IMMUTABLE, D3D11_BIND_SHADER_RESOURCE, 0, 0 };
        D3D11_SUBRESOURCE_DATA initData{ &zero, 4, 4 };
        hr = d->CreateTexture2D(&td, &initData, &blackTex);
        if (FAILED(hr)) return hr;
        hr = d->CreateShaderResourceView(blackTex.Get(), nullptr, &blackSrv);
        if (FAILED(hr)) return hr;
        hr = BuildCloudNoiseLut(d.Get(), cloudNoiseTex, cloudNoiseSrv);
        ready = SUCCEEDED(hr);
        return hr;
    }

    HRESULT CacheRtv(ID3D11Texture2D* tex, ComPtr<ID3D11RenderTargetView>& rtv) {
        if (rtv) {
            ComPtr<ID3D11Resource> res;
            rtv->GetResource(&res);
            if (res.Get() == static_cast<ID3D11Resource*>(tex)) return S_OK;
        }
        D3D11_TEXTURE2D_DESC desc{};
        tex->GetDesc(&desc);
        InterlockedExchange(&textureFormat, LONG(desc.Format));
        D3D11_RENDER_TARGET_VIEW_DESC view{};
        view.Format = TypedFormat(desc.Format);
        view.ViewDimension = D3D11_RTV_DIMENSION_TEXTURE2D;
        return device->CreateRenderTargetView(tex, &view, rtv.ReleaseAndGetAddressOf());
    }

    static bool ViewsTexture(ID3D11ShaderResourceView* srv, ID3D11Texture2D* tex) {
        if (!srv) return false;
        ComPtr<ID3D11Resource> resource;
        srv->GetResource(&resource);
        return resource.Get() == static_cast<ID3D11Resource*>(tex);
    }

    HRESULT CacheAutoSrv(ID3D11Texture2D* tex, ComPtr<ID3D11ShaderResourceView>& srv) {
        if (!tex) {
            srv.Reset();
            return S_OK;
        }
        D3D11_TEXTURE2D_DESC desc{};
        tex->GetDesc(&desc);
        InterlockedExchange(&textureFormat, LONG(desc.Format));
        if (ViewsTexture(srv.Get(), tex)) return S_OK;
        D3D11_SHADER_RESOURCE_VIEW_DESC view{};
        view.Format = TypedFormat(desc.Format);
        view.ViewDimension = D3D11_SRV_DIMENSION_TEXTURE2D;
        view.Texture2D.MipLevels = desc.MipLevels;
        return device->CreateShaderResourceView(tex, &view, srv.ReleaseAndGetAddressOf());
    }

    HRESULT CacheCoverageSrv(ID3D11Texture2D* tex, ComPtr<ID3D11ShaderResourceView>& srv, UINT w, UINT h) {
        if (!tex) { srv.Reset(); return S_OK; }
        D3D11_TEXTURE2D_DESC desc{};
        tex->GetDesc(&desc);
        if (desc.Width != w || desc.Height != h || desc.SampleDesc.Count != 1) return E_INVALIDARG;
        if (ViewsTexture(srv.Get(), tex)) return S_OK;
        D3D11_SHADER_RESOURCE_VIEW_DESC view{};
        view.Format = DXGI_FORMAT_R8G8B8A8_UNORM;
        view.ViewDimension = D3D11_SRV_DIMENSION_TEXTURE2D;
        view.Texture2D.MipLevels = 1;
        return device->CreateShaderResourceView(tex, &view, srv.ReleaseAndGetAddressOf());
    }

    template<typename T>
    void WriteCb(ID3D11Buffer* cb, const T& data) {
        D3D11_MAPPED_SUBRESOURCE mapped{};
        if (SUCCEEDED(ctx->Map(cb, 0, D3D11_MAP_WRITE_DISCARD, 0, &mapped))) {
            std::memcpy(mapped.pData, &data, sizeof(T));
            ctx->Unmap(cb, 0);
        }
    }

    HRESULT SyncPeakWall() {
        std::shared_ptr<const PeakWall> wall;
        {
            std::lock_guard<std::mutex> lock(peakWallMutex);
            wall = stagedPeakWall;
        }
        if (uploadedPeakWall == wall) return S_OK;
        ComPtr<ID3D11ShaderResourceView> srv;
        if (wall) {
            const D3D11_TEXTURE2D_DESC td{
                wall->width, wall->height, 1, 1, DXGI_FORMAT_R8_UNORM, {1, 0},
                D3D11_USAGE_IMMUTABLE, D3D11_BIND_SHADER_RESOURCE, 0, 0
            };
            const D3D11_SUBRESOURCE_DATA init{ wall->thresholds.data(), wall->width, 0 };
            ComPtr<ID3D11Texture2D> tex;
            HRESULT hr = device->CreateTexture2D(&td, &init, &tex);
            if (FAILED(hr)) return hr;
            hr = device->CreateShaderResourceView(tex.Get(), nullptr, &srv);
            if (FAILED(hr)) return hr;
        }
        peakWallSrv = std::move(srv);
        uploadedPeakWall = std::move(wall);
        return S_OK;
    }

    void BindCommon(ID3D11Buffer* cb) {
        ID3D11Buffer* nullBuf = nullptr;
        UINT zero = 0;
        ctx->IASetInputLayout(nullptr);
        ctx->IASetVertexBuffers(0, 1, &nullBuf, &zero, &zero);
        ctx->IASetIndexBuffer(nullptr, DXGI_FORMAT_R16_UINT, 0);
        ctx->IASetPrimitiveTopology(D3D11_PRIMITIVE_TOPOLOGY_TRIANGLELIST);
        ctx->GSSetShader(nullptr, nullptr, 0);
        ctx->HSSetShader(nullptr, nullptr, 0);
        ctx->DSSetShader(nullptr, nullptr, 0);
        ctx->OMSetDepthStencilState(noDepth.Get(), 0);
        ctx->RSSetState(raster.Get());
        ctx->RSSetScissorRects(0, nullptr);
        ctx->VSSetShader(vs.Get(), nullptr, 0);
        ctx->VSSetConstantBuffers(0, 1, &nullBuf);
        ctx->PSSetConstantBuffers(0, 1, &cb);
        ID3D11SamplerState* sams[4]{ linearClamp.Get(), linearMirror.Get(), pointClamp.Get(), linearWrap.Get() };
        ctx->PSSetSamplers(0, 4, sams);
        ID3D11ShaderResourceView* wall = peakWallSrv ? peakWallSrv.Get() : blackSrv.Get();
        ctx->PSSetShaderResources(3, 1, &wall);
    }

    void DrawPass(ID3D11RenderTargetView* target, UINT w, UINT h, ID3D11PixelShader* ps,
                  ID3D11ShaderResourceView* a, ID3D11ShaderResourceView* b, ID3D11BlendState* blend) {
#ifdef TM_PERF_DRAW_BEGIN
        TM_PERF_DRAW_BEGIN(ctx.Get(), ps);
#endif
        ctx->OMSetRenderTargets(1, &target, nullptr);
        const D3D11_VIEWPORT vp{ 0, 0, float(w), float(h), 0, 1 };
        ctx->RSSetViewports(1, &vp);
        ctx->OMSetBlendState(blend, nullptr, ~0u);
        ctx->PSSetShader(ps, nullptr, 0);
        ID3D11ShaderResourceView* input[2]{ a ? a : blackSrv.Get(), b ? b : blackSrv.Get() };
        ctx->PSSetShaderResources(0, 2, input);
        ctx->Draw(3, 0);
        ID3D11ShaderResourceView* clear[2]{};
        ctx->PSSetShaderResources(0, 2, clear);
        ctx->OMSetRenderTargets(0, nullptr, nullptr);
#ifdef TM_PERF_DRAW_END
        TM_PERF_DRAW_END(ctx.Get());
#endif
    }

    HRESULT DrawOptimizedSky(UINT w, UINT h, UINT cap = 360u, bool captureRaw = false) {
        if (!captureRaw) skyRaw = {};
        const UINT ch = (std::min)(h, cap);
        const UINT cw = (std::max)(1u, UINT(float(w) * float(ch) / float(h) + 0.5f));
        HRESULT hr = atmosphereRaw.Make(device.Get(), cw, ch, DXGI_FORMAT_R16G16B16A16_FLOAT, true);
        if (FAILED(hr)) return hr;
        hr = cloudRaw.Make(device.Get(), cw, ch, DXGI_FORMAT_R16G16B16A16_FLOAT, true);
        if (FAILED(hr)) return hr;

        DrawPass(atmosphereRaw.rtv.Get(), cw, ch, atmospherePs.Get(), nullptr, nullptr, replaceRgba.Get());
        DrawPass(cloudRaw.rtv.Get(), cw, ch, cloudLutPs.Get(), cloudNoiseSrv.Get(), nullptr, replaceRgba.Get());
        ID3D11ShaderResourceView* clouds = cloudRaw.srv.Get();
        ctx->PSSetShaderResources(2, 1, &clouds);
        DrawPass(compositeRtv.Get(), w, h, riftResolvePs.Get(), atmosphereRaw.srv.Get(), rainSrv.Get(), replaceRgba.Get());
        if (captureRaw) {
            hr = skyRaw.Make(device.Get(), w, h, DXGI_FORMAT_R16G16B16A16_FLOAT, true);
            if (SUCCEEDED(hr))
                DrawPass(skyRaw.rtv.Get(), w, h, resolveRawPs.Get(), atmosphereRaw.srv.Get(), rainSrv.Get(), replaceRgba.Get());
        }
        clouds = nullptr;
        ctx->PSSetShaderResources(2, 1, &clouds);
        return hr;
    }

    HRESULT DrawSky(const SkyPacket& p) {
        InterlockedExchange(&skyStage, 1);
        HRESULT hr = Init(p.compositeRt.Get());
        if (FAILED(hr)) return hr;

        D3D11_TEXTURE2D_DESC desc{};
        p.compositeRt->GetDesc(&desc);
        if (desc.SampleDesc.Count != 1 || desc.Width == 0 || desc.Height == 0) return DXGI_ERROR_UNSUPPORTED;
        const UINT w = desc.Width, h = desc.Height;

        InterlockedExchange(&skyStage, 2);
        const float safeAspect = p.frame.aspect > 0.25f ? p.frame.aspect : 0.25f;
        const UINT lh = 144u;
        const UINT lw = UINT(std::clamp(int(144.0f * safeAspect + 0.5f), 64, 512));
        hr = riftLightCore.Make(device.Get(), lw, lh, DXGI_FORMAT_R16_FLOAT, true);
        if (FAILED(hr)) return hr;
        hr = riftLightHalo.Make(device.Get(), lw, lh, DXGI_FORMAT_R16_FLOAT, true);
        if (FAILED(hr)) return hr;
        hr = riftLightTmp.Make(device.Get(), lw, lh, DXGI_FORMAT_R16_FLOAT, true);
        if (FAILED(hr)) return hr;
        InterlockedExchange(&skyStage, 21);
        hr = CacheRtv(p.compositeRt.Get(), compositeRtv);
        if (FAILED(hr)) return hr;
        InterlockedExchange(&skyStage, 4);
        hr = CacheAutoSrv(p.rainTex.Get(), rainSrv);
        if (FAILED(hr)) return hr;

        InterlockedExchange(&skyStage, 5);
        SkyFrame f = p.frame;

        hr = SyncPeakWall();
        if (FAILED(hr)) return hr;
        StateGuard guard(ctx.Get());
        WriteCb(skyCb.Get(), f);
        BindCommon(skyCb.Get());

#ifdef TM_PERF_SKY_DRAW
        hr = TM_PERF_SKY_DRAW(w, h);
#else
        hr = DrawOptimizedSky(w, h);
#endif
        if (FAILED(hr)) return hr;

        DrawPass(riftLightCore.rtv.Get(), lw, lh, riftLightMaskPs.Get(), nullptr, nullptr, replaceRgba.Get());
        const float spread = f.riftLightSpread > 0.25f ? f.riftLightSpread : 0.25f;
        const float padW = (f.viewW > 1.0f ? f.viewW : 1.0f) * 1.32f;
        const float padH = (f.viewH > 1.0f ? f.viewH : 1.0f) * 1.32f;
        RiftLightFrame bf{};
        ID3D11Buffer* rlb = riftLightCb.Get();
        ctx->PSSetConstantBuffers(0, 1, &rlb);
        bf.blurStepX = (0.50f * spread) / padW; bf.blurStepY = 0.0f;
        WriteCb(rlb, bf);
        DrawPass(riftLightTmp.rtv.Get(), lw, lh, riftLightBlurPs.Get(), riftLightCore.srv.Get(), nullptr, replaceRgba.Get());
        bf.blurStepX = 0.0f; bf.blurStepY = (0.50f * spread) / padH;
        WriteCb(rlb, bf);
        DrawPass(riftLightCore.rtv.Get(), lw, lh, riftLightBlurPs.Get(), riftLightTmp.srv.Get(), nullptr, replaceRgba.Get());
        bf.blurStepX = (1.35f * spread) / padW; bf.blurStepY = 0.0f;
        WriteCb(rlb, bf);
        DrawPass(riftLightTmp.rtv.Get(), lw, lh, riftLightBlurPs.Get(), riftLightCore.srv.Get(), nullptr, replaceRgba.Get());
        bf.blurStepX = 0.0f; bf.blurStepY = (1.35f * spread) / padH;
        WriteCb(rlb, bf);
        DrawPass(riftLightHalo.rtv.Get(), lw, lh, riftLightBlurPs.Get(), riftLightTmp.srv.Get(), nullptr, replaceRgba.Get());
        return S_OK;
    }

    HRESULT AcquireActiveOutput(ComPtr<ID3D11RenderTargetView>& output, D3D11_TEXTURE2D_DESC& desc) {
        ctx->OMGetRenderTargets(1, &output, nullptr);
        if (!output) return DXGI_ERROR_INVALID_CALL;
        D3D11_RENDER_TARGET_VIEW_DESC view{};
        output->GetDesc(&view);
        if (view.ViewDimension != D3D11_RTV_DIMENSION_TEXTURE2D || view.Texture2D.MipSlice != 0) return DXGI_ERROR_UNSUPPORTED;

        ComPtr<ID3D11Resource> outputRes;
        output->GetResource(&outputRes);
        ComPtr<ID3D11Texture2D> outputTex;
        HRESULT hr = outputRes.As(&outputTex);
        if (FAILED(hr)) return hr;
        outputTex->GetDesc(&desc);
        if (desc.SampleDesc.Count != 1 || desc.Width == 0 || desc.Height == 0) return DXGI_ERROR_UNSUPPORTED;
        return S_OK;
    }

    HRESULT DrawSun(const SunPacket& p) {
#ifdef TM_PERF_SUN_SKY_SRV
        ID3D11ShaderResourceView* sunSkySrv = TM_PERF_SUN_SKY_SRV();
#else
        ID3D11ShaderResourceView* sunSkySrv = cloudRaw.srv.Get();
#endif
        if (!device || !sunSkySrv) return S_FALSE;

        ComPtr<ID3D11RenderTargetView> output;
        D3D11_TEXTURE2D_DESC desc{};
        HRESULT hr = AcquireActiveOutput(output, desc);
        if (FAILED(hr)) return hr;

        const UINT w = desc.Width, h = desc.Height;
        const UINT mw = (w + 3) / 4, mh = (h + 3) / 4;
        SunFrame f = p.frame;
        if ((f.samples != 2 && f.samples != 4 && f.samples != 8) || f.cropX < 0 || f.cropY < 0 ||
            f.cropW <= 0 || f.cropH <= 0 || f.cropX >= int(mw) || f.cropY >= int(mh) ||
            f.cropW > int(mw) - f.cropX || f.cropH > int(mh) - f.cropY) return E_INVALIDARG;

        f.gridW = float(mw);
        f.gridH = float(mh);
        const UINT cw = UINT(f.cropW * f.samples), ch = UINT(f.cropH * f.samples);

        hr = sunMask.Make(device.Get(), mw, mh, DXGI_FORMAT_R16_FLOAT, true);
        if (FAILED(hr)) return hr;
        hr = sunLight.Make(device.Get(), mw, mh, DXGI_FORMAT_R16_FLOAT, true);
        if (FAILED(hr)) return hr;

        if (p.terrainTex) {
            hr = CacheCoverageSrv(p.terrainTex.Get(), terrainSrv, cw, ch);
            if (FAILED(hr)) return hr;
        } else {
            terrainSrv.Reset();
        }

        hr = SyncPeakWall();
        if (FAILED(hr)) return hr;
        StateGuard guard(ctx.Get());
        WriteCb(sunCb.Get(), f);
        BindCommon(sunCb.Get());

        DrawPass(sunMask.rtv.Get(), mw, mh, sunMaskPs.Get(), sunSkySrv, terrainSrv.Get(), replaceRgba.Get());
        if (f.debug == 0.0f || f.debug == 3.0f) {
            DrawPass(sunLight.rtv.Get(), mw, mh, sunScatterPs.Get(), sunMask.srv.Get(), nullptr, replaceRgba.Get());
        }
        ID3D11ShaderResourceView* vis = (f.debug == 1.0f) ? sunMask.srv.Get() : sunLight.srv.Get();
        DrawPass(output.Get(), w, h, sunCompPs.Get(), vis, nullptr, (f.debug > 0.5f) ? replaceRgb.Get() : addRgb.Get());
        return S_OK;
    }

    HRESULT DrawRiftLight(const RiftLightFrame& f) {
        if (!device || !riftLightCore.srv || !riftLightHalo.srv) return S_FALSE;

        ComPtr<ID3D11RenderTargetView> output;
        D3D11_TEXTURE2D_DESC desc{};
        HRESULT hr = AcquireActiveOutput(output, desc);
        if (FAILED(hr)) return hr;

        StateGuard guard(ctx.Get());
        WriteCb(riftLightCb.Get(), f);
        BindCommon(riftLightCb.Get());
        DrawPass(output.Get(), desc.Width, desc.Height, riftLightCompPs.Get(),
                 riftLightCore.srv.Get(), riftLightHalo.srv.Get(),
                 (f.debugMode > 0.5f) ? replaceRgb.Get() : addRgb.Get());
        return S_OK;
    }

    void PrepareCatalogue(UINT width, const EmpFrame& f) {
        const int x0 = int(f.starX * width) - int(width), y0 = int(f.starY * 316) - 316;
        if (starWidth == width && originX == x0 && originY == y0) return;
        starWidth = width; originX = x0; originY = y0;
        starIndices.Reset(); starCount = 0;
        auto hash = [](int x, int y) {
            UINT h = UINT(x + 1024) * 1664525u + UINT(y + 2048) * 1013904223u;
            h ^= h >> 16; h *= 2246822519u; h ^= h >> 13; h *= 3266489917u; h ^= h >> 16;
            return float(h & 0xffffffu) / 16777216.f;
        };
        std::vector<UINT> ids;
        ids.reserve(width * 42);
        for (UINT y = 0; y < 632; ++y) for (UINT x = 0; x < 2 * width; ++x) {
            if (hash(x0 + int(x) + 13, y0 + int(y) + 91) <= .9958f) continue;
            const UINT base = (y * 2 * width + x) * 6;
            for (UINT corner = 0; corner < 6; ++corner) ids.push_back(base + corner);
        }
        if (ids.empty()) return;
        D3D11_BUFFER_DESC desc{};
        desc.ByteWidth = UINT(ids.size() * sizeof(UINT));
        desc.Usage = D3D11_USAGE_IMMUTABLE;
        desc.BindFlags = D3D11_BIND_INDEX_BUFFER;
        D3D11_SUBRESOURCE_DATA init{ids.data(), 0, 0};
        if (SUCCEEDED(device->CreateBuffer(&desc, &init, &starIndices))) starCount = UINT(ids.size());
    }
    void RecordCargo(const EmpFrame& f) {
        const int tick = int(f.warpTime * 32.f);
        const float x = f.camX + (f.cargoX - .5f) * f.viewW;
        const float y = f.camY + (f.cargoY - .5f) * f.viewH;
        if (cargoTick < 0 || tick < cargoTick || tick - cargoTick >= 64) {
            for (auto& p : cargo.origins) { p[0] = x; p[1] = y; }
        } else if (tick > cargoTick) {
            const auto& prev = cargo.origins[cargoTick & 63];
            for (int i = cargoTick + 1; i <= tick; ++i) {
                const float u = float(i - cargoTick) / float(tick - cargoTick);
                auto& p = cargo.origins[i & 63];
                p[0] = prev[0] + (x - prev[0]) * u;
                p[1] = prev[1] + (y - prev[1]) * u;
            }
        }
        cargoTick = tick;
    }
    void DrawCargo() {
        ctx->OMSetRenderTargets(1, warpScene.rtv.GetAddressOf(), nullptr);
        ctx->OMSetBlendState(addRgb.Get(), nullptr, ~0u);
        ctx->IASetPrimitiveTopology(D3D11_PRIMITIVE_TOPOLOGY_POINTLIST);
        ctx->VSSetShader(cargoVs.Get(), nullptr, 0);
        ctx->VSSetConstantBuffers(0, 1, empCb.GetAddressOf());
        ctx->PSSetShader(starlightPs.Get(), nullptr, 0);
        ctx->Draw(256 * 5, 0);
        ctx->OMSetRenderTargets(0, nullptr, nullptr);
        ctx->IASetPrimitiveTopology(D3D11_PRIMITIVE_TOPOLOGY_TRIANGLELIST);
    }
    HRESULT DrawEmp(const EmpPacket& packet) {
        if (!ready) return S_FALSE;
        HRESULT hr = CacheRtv(packet.target.Get(), empRtv);
        if (FAILED(hr)) return hr;
        hr = CacheAutoSrv(packet.scene.Get(), empSceneSrv);
        if (FAILED(hr)) return hr;
        if (packet.terrain) {
            hr = CacheAutoSrv(packet.terrain.Get(), empTerrainSrv);
            if (FAILED(hr)) return hr;
            hr = CacheRtv(packet.scene.Get(), empSceneRtv);
            if (FAILED(hr)) return hr;
        }
        D3D11_TEXTURE2D_DESC desc{};
        packet.target->GetDesc(&desc);

        StateGuard guard(ctx.Get());
        const auto& f = packet.frame;
        const bool particles = f.warpActive > .5f && f.warpTime >= 18.012545f && f.warpTime < 35.467091f;
        if (particles) RecordCargo(f);
        else cargoTick = -1;
        if (f.warpActive > .5f) {
            const UINT zoom = f.pixelPerfect > .5f ? 1u : (std::max)(1u, (std::min)(desc.Width / 562u, desc.Height / 316u));
            const UINT w = (desc.Width + zoom - 1) / zoom, h = (desc.Height + zoom - 1) / zoom;
            const UINT catalogueWidth = (std::max)(1u, UINT(316.f * f.aspect + .5f));
            cargo.frame = f;
            cargo.gridW = float(w); cargo.gridH = float(h); cargo.zoom = float(zoom);
            WriteCb(empCb.Get(), cargo);
            BindCommon(empCb.Get());
            hr = warpScene.Make(device.Get(), w, h, DXGI_FORMAT_R16G16B16A16_FLOAT, true);
            if (FAILED(hr)) return hr;
            ID3D11ShaderResourceView* stars = nullptr;
            if (packet.frame.warpTime < 90.012545f) PrepareCatalogue(catalogueWidth, packet.frame);
            if (packet.frame.warpTime >= 35.467091f && packet.frame.warpTime < 90.012545f) {
                hr = starField.Make(device.Get(), w, h, DXGI_FORMAT_R16G16B16A16_FLOAT, true);
                if (FAILED(hr)) return hr;
                const float black[4]{};
                ctx->ClearRenderTargetView(starField.rtv.Get(), black);
                const D3D11_VIEWPORT vp{ 0, 0, float(w), float(h), 0, 1 };
                ctx->RSSetViewports(1, &vp);
                ctx->OMSetRenderTargets(1, starField.rtv.GetAddressOf(), nullptr);
                ctx->OMSetBlendState(addRgb.Get(), nullptr, ~0u);
                ctx->IASetPrimitiveTopology(D3D11_PRIMITIVE_TOPOLOGY_TRIANGLELIST);
                const UINT layers = packet.frame.warpTime < 81.285273f ? 4u : 7u;
                ctx->VSSetShader(catalogueVs.Get(), nullptr, 0);
                ctx->VSSetConstantBuffers(0, 1, empCb.GetAddressOf());
                ctx->PSSetShader(starlightPs.Get(), nullptr, 0);
                if (starIndices) {
                    ctx->IASetIndexBuffer(starIndices.Get(), DXGI_FORMAT_R32_UINT, 0);
                    ctx->DrawIndexedInstanced(starCount, layers, 0, 0, 0);
                } else ctx->DrawInstanced(6 * 4 * catalogueWidth * 316, layers, 0, 0);
                ctx->OMSetRenderTargets(0, nullptr, nullptr);
                BindCommon(empCb.Get());
                stars = starField.srv.Get();
            }
            DrawPass(warpScene.rtv.Get(), w, h, warpPs.Get(), nullptr, stars, replaceRgba.Get());
            if (particles) DrawCargo();
            ctx->VSSetShader(presentVs.Get(), nullptr, 0);
            ctx->VSSetConstantBuffers(0, 1, empCb.GetAddressOf());
            auto* world = f.warpTime < 35.467091f ? empSceneSrv.Get() : nullptr;
            DrawPass(empRtv.Get(), desc.Width, desc.Height, presentPs.Get(), world, warpScene.srv.Get(), replaceRgb.Get());
            return S_OK;
        }
        WriteCb(empCb.Get(), f);
        BindCommon(empCb.Get());
        if (packet.terrain)
            DrawPass(empSceneRtv.Get(), desc.Width, desc.Height, empSurfacePs.Get(), nullptr, empTerrainSrv.Get(), addRgb.Get());
        DrawPass(empRtv.Get(), desc.Width, desc.Height, empPs.Get(), empSceneSrv.Get(), nullptr, replaceRgb.Get());
        return S_OK;
    }
} gpu;

void __stdcall RenderSkyEvent(int, void* data) {
    std::unique_ptr<SkyPacket> packet(static_cast<SkyPacket*>(data));
    if (!packet) return;
    HRESULT hr = gpu.DrawSky(*packet);
    InterlockedExchange(&skyStatus, FAILED(hr) ? hr : 1);
}

void __stdcall RenderSunEvent(int, void* data) {
    std::unique_ptr<SunPacket> packet(static_cast<SunPacket*>(data));
    if (!packet) return;
    HRESULT hr = gpu.DrawSun(*packet);
    InterlockedExchange(&sunStatus, FAILED(hr) ? hr : (hr == S_OK ? 2 : 0));
}

void __stdcall RenderRiftLightEvent(int, void* data) {
    std::unique_ptr<RiftLightFrame> packet(static_cast<RiftLightFrame*>(data));
    if (!packet) return;
    HRESULT hr = gpu.DrawRiftLight(*packet);
    InterlockedExchange(&riftLightStatus, FAILED(hr) ? hr : (hr == S_OK ? 3 : 0));
}

void __stdcall RenderEmpEvent(int, void* data) {
    std::unique_ptr<EmpPacket> packet(static_cast<EmpPacket*>(data));
    if (!packet) return;
    HRESULT hr = gpu.DrawEmp(*packet);
    InterlockedExchange(&empStatus, FAILED(hr) ? hr : (hr == S_OK ? 4 : 0));
}
}

extern "C" {
__declspec(dllexport) int __cdecl TM_Version() { return 13; }
__declspec(dllexport) HRESULT __cdecl TM_SetPeakWall(const uint8_t* data, int width, int height) {
    std::shared_ptr<PeakWall> wall;
    if (data) {
        if (width != 1024 || height != 1728) return E_INVALIDARG;
        try {
            wall = std::make_shared<PeakWall>();
            wall->width = UINT(width);
            wall->height = UINT(height);
            wall->thresholds.assign(data, data + size_t(width) * size_t(height));
        } catch (const std::bad_alloc&) {
            return E_OUTOFMEMORY;
        }
    }
    std::lock_guard<std::mutex> lock(peakWallMutex);
    stagedPeakWall = std::move(wall);
    return S_OK;
}
__declspec(dllexport) auto __cdecl TM_SkyEvent() -> decltype(&RenderSkyEvent) { return &RenderSkyEvent; }
__declspec(dllexport) auto __cdecl TM_SunEvent() -> decltype(&RenderSunEvent) { return &RenderSunEvent; }
__declspec(dllexport) auto __cdecl TM_RiftLightEvent() -> decltype(&RenderRiftLightEvent) { return &RenderRiftLightEvent; }
__declspec(dllexport) auto __cdecl TM_EmpEvent() -> decltype(&RenderEmpEvent) { return &RenderEmpEvent; }
__declspec(dllexport) int __cdecl TM_Status() {
    LONG sky = InterlockedCompareExchange(&skyStatus, 0, 0);
    LONG sun = InterlockedCompareExchange(&sunStatus, 0, 0);
    LONG rl  = InterlockedCompareExchange(&riftLightStatus, 0, 0);
    LONG emp = InterlockedCompareExchange(&empStatus, 0, 0);
    if (sky < 0) return sky;
    if (sun < 0) return sun;
    if (rl  < 0) return rl;
    if (emp < 0) return emp;
    return (std::max)({ sky, sun, rl, emp });
}
__declspec(dllexport) const char* __cdecl TM_Diagnostics() {
    static char text[200];
    sprintf_s(text, "sky=0x%08lX sun=0x%08lX riftLight=0x%08lX emp=0x%08lX stage=%ld textureFormat=%ld",
              skyStatus, sunStatus, riftLightStatus, empStatus, skyStage, textureFormat);
    return text;
}

__declspec(dllexport) void* __cdecl TM_PrepareSky(IUnknown* compositeRt, IUnknown* rainTex, const SkyFrame* frame) {
    if (!compositeRt || !frame) return nullptr;
    auto packet = std::unique_ptr<SkyPacket>(new (std::nothrow) SkyPacket{});
    if (!packet) return nullptr;
    HRESULT hr = compositeRt->QueryInterface(IID_PPV_ARGS(&packet->compositeRt));
    if (SUCCEEDED(hr) && rainTex) hr = rainTex->QueryInterface(IID_PPV_ARGS(&packet->rainTex));
    if (FAILED(hr)) { InterlockedExchange(&skyStatus, hr); return nullptr; }
    packet->frame = *frame;
    return packet.release();
}

__declspec(dllexport) void* __cdecl TM_PrepareSun(IUnknown* terrainTex, const SunFrame* frame) {
    if (!frame) return nullptr;
    auto packet = std::unique_ptr<SunPacket>(new (std::nothrow) SunPacket{});
    if (!packet) return nullptr;
    if (terrainTex) {
        HRESULT hr = terrainTex->QueryInterface(IID_PPV_ARGS(&packet->terrainTex));
        if (FAILED(hr)) { InterlockedExchange(&sunStatus, hr); return nullptr; }
    }
    packet->frame = *frame;
    return packet.release();
}

__declspec(dllexport) void* __cdecl TM_PrepareRiftLight(const RiftLightFrame* frame) {
    if (!frame) return nullptr;
    auto packet = std::unique_ptr<RiftLightFrame>(new (std::nothrow) RiftLightFrame{});
    if (!packet) return nullptr;
    *packet = *frame;
    return packet.release();
}

__declspec(dllexport) void* __cdecl TM_PrepareEmp(IUnknown* scene, IUnknown* target, IUnknown* terrain, const EmpFrame* frame) {
    if (!scene || !target || !frame) return nullptr;
    auto packet = std::unique_ptr<EmpPacket>(new (std::nothrow) EmpPacket{});
    if (!packet) return nullptr;
    HRESULT hr = scene->QueryInterface(IID_PPV_ARGS(&packet->scene));
    if (SUCCEEDED(hr)) hr = target->QueryInterface(IID_PPV_ARGS(&packet->target));
    if (SUCCEEDED(hr) && terrain) hr = terrain->QueryInterface(IID_PPV_ARGS(&packet->terrain));
    if (FAILED(hr)) { InterlockedExchange(&empStatus, hr); return nullptr; }
    packet->frame = *frame;
    return packet.release();
}
}
