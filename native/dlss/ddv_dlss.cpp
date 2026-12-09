// ddv_dlss: the mod's bridge to NVIDIA DLSS (Direct3D 11), for the VR eyes. Built by native/dlss/build.ps1 against
// NVIDIA's DLSS SDK (tools/get-dlss-sdk.ps1; NVIDIA's own licence, native/dlss-sdk/LICENSE.txt). At runtime
// NVIDIA's nvngx_dlss.dll must sit next to this DLL (the plugin folder).
//
// Everything that touches the GPU runs on Unity's render thread, from CommandBuffer.IssuePluginEventAndData:
//   event 1 (Init):     start NGX on the device of a texture the mod hands over
//   event 2 (Evaluate): one eye's DLSS pass (its own DLSS instance, so its own history)
//   event 3 (Shutdown): release the instances and NGX
//   event 4 (Composite): lay the VR UI (drawn apart from the world, see UiPass.cs) over an eye's finished
//                        picture, premultiplied alpha; needs no NGX
//   event 5 (SaveDepth): keep a copy of an eye's world depth (URP's pooled depth texture is reused by the other eye)
//   event 6 (UiTarget):  ready an eye's UI picture before the UI camera draws: cleared to transparent, its depth
//                        set to the world's (event 5's copy, scaled to the UI's size), so the UI is hidden where
//                        the world (a hand) is in front of it
// Unity invalidates its cached D3D11 state after a plugin event, so the state NGX leaves behind is harmless.
//
// The eye's colour is copied into a texture of our own (typed UNORM, so DLSS can read it and write its output as
// an unordered-access view, which an sRGB format can't be); the output is copied back. The bytes stay
// sRGB-encoded both ways (DLSS runs in its LDR mode), so no gamma conversion happens.

#define WIN32_LEAN_AND_MEAN
#include <windows.h>
#include <d3d11.h>
#include <d3dcompiler.h>
#include <cstdio>
#include <cstring>
#include <deque>
#include <mutex>
#include <string>

#include "nvsdk_ngx.h"
#include "nvsdk_ngx_defs.h"
#include "nvsdk_ngx_helpers.h"

#define EXPORT extern "C" __declspec(dllexport)

// ---------- log lines for the mod (it polls DDV_DLSS_PopLog once per frame) ----------
static std::mutex g_logLock;
static std::deque<std::string> g_log;

static void Log(const char* fmt, ...)
{
	char buf[1024];
	va_list ap;
	va_start(ap, fmt);
	vsnprintf(buf, sizeof(buf), fmt, ap);
	va_end(ap);
	std::lock_guard<std::mutex> l(g_logLock);
	if (g_log.size() < 256)
	{
		g_log.emplace_back(buf);
	}
}

static void NVSDK_CONV NgxLog(const char* message, NVSDK_NGX_Logging_Level, NVSDK_NGX_Feature)
{
	// NGX lines end with a newline
	std::string s(message ? message : "");
	while (!s.empty() && (s.back() == '\n' || s.back() == '\r'))
	{
		s.pop_back();
	}
	Log("NGX: %s", s.c_str());
}

EXPORT int DDV_DLSS_PopLog(char* buf, int size)
{
	std::lock_guard<std::mutex> l(g_logLock);
	if (g_log.empty() || buf == nullptr || size <= 1)
	{
		return 0;
	}
	std::string s = g_log.front();
	g_log.pop_front();
	int n = (int)s.size() < size - 1 ? (int)s.size() : size - 1;
	memcpy(buf, s.data(), n);
	buf[n] = 0;
	return n;
}

// ---------- state ----------
struct InitData
{
	void* anyTexture;           // any Unity texture: its device is the one Unity renders with
	wchar_t dllDir[260];        // where nvngx_dlss.dll is (the plugin folder)
	wchar_t dataDir[260];       // where NGX may write its logs
	int verboseLog;
};

struct EvalData
{
	int eye;                    // 0 = left, 1 = right
	int reset;                  // 1: drop the history (camera cut)
	void* color;                // the eye's texture: read, then overwritten with DLSS's result
	void* depth;                // URP's depth texture of this eye
	void* motion;               // URP's motion vector texture of this eye
	unsigned renderWidth, renderHeight;
	unsigned outWidth, outHeight;
	float jitterX, jitterY;     // sub-pixel jitter of this frame, render pixels
	float mvScaleX, mvScaleY;   // motion vectors to render pixels
	int quality;                // NVSDK_NGX_PerfQuality_Value
	int preset;                 // NVSDK_NGX_DLSS_Hint_Render_Preset (0 = DLSS's default)
	int flags;                  // NVSDK_NGX_DLSS_Feature_Flags
	void* output;               // upscaling: the full-size texture DLSS's result goes to (outWidth x outHeight);
	                            // null: back into color (DLAA, same size)
};

struct Eye
{
	NVSDK_NGX_Handle* handle = nullptr;
	unsigned rw = 0, rh = 0, ow = 0, oh = 0;
	int quality = -1, preset = -1, flags = -1;
	ID3D11Texture2D* in = nullptr;
	ID3D11Texture2D* out = nullptr;
	DXGI_FORMAT inFormat = DXGI_FORMAT_UNKNOWN;
	int failures = 0;
};

static ID3D11Device* g_device = nullptr;
static ID3D11DeviceContext* g_ctx = nullptr;
static NVSDK_NGX_Parameter* g_params = nullptr;
static volatile LONG g_status = 0;       // 0 not started, 1 ready, -1 failed / not available
static Eye g_eyes[2];

EXPORT int DDV_DLSS_Status() { return g_status; }

template <class T> static void Release(T*& p)
{
	if (p)
	{
		p->Release();
		p = nullptr;
	}
}

static void ReleaseEye(Eye& e)
{
	if (e.handle)
	{
		NVSDK_NGX_D3D11_ReleaseFeature(e.handle);
		e.handle = nullptr;
	}
	Release(e.in);
	Release(e.out);
	e.rw = e.rh = e.ow = e.oh = 0;
	e.quality = e.preset = e.flags = -1;
}

// The typed, non-sRGB format of a colour texture's family (the eye textures are sRGB, often created typeless).
static DXGI_FORMAT Unorm(DXGI_FORMAT f)
{
	switch (f)
	{
	case DXGI_FORMAT_R8G8B8A8_TYPELESS:
	case DXGI_FORMAT_R8G8B8A8_UNORM_SRGB:
	case DXGI_FORMAT_R8G8B8A8_UNORM:
		return DXGI_FORMAT_R8G8B8A8_UNORM;
	case DXGI_FORMAT_B8G8R8A8_TYPELESS:
	case DXGI_FORMAT_B8G8R8A8_UNORM_SRGB:
	case DXGI_FORMAT_B8G8R8A8_UNORM:
		return DXGI_FORMAT_B8G8R8A8_UNORM;
	case DXGI_FORMAT_R16G16B16A16_TYPELESS:
		return DXGI_FORMAT_R16G16B16A16_FLOAT;
	case DXGI_FORMAT_R10G10B10A2_TYPELESS:
		return DXGI_FORMAT_R10G10B10A2_UNORM;
	default:
		return f;
	}
}

static ID3D11Texture2D* MakeTexture(unsigned w, unsigned h, DXGI_FORMAT f, bool uav)
{
	D3D11_TEXTURE2D_DESC d = {};
	d.Width = w;
	d.Height = h;
	d.MipLevels = 1;
	d.ArraySize = 1;
	d.Format = f;
	d.SampleDesc.Count = 1;
	d.Usage = D3D11_USAGE_DEFAULT;
	d.BindFlags = D3D11_BIND_SHADER_RESOURCE | (uav ? D3D11_BIND_UNORDERED_ACCESS : 0);
	ID3D11Texture2D* t = nullptr;
	HRESULT hr = g_device->CreateTexture2D(&d, nullptr, &t);
	if (FAILED(hr))
	{
		Log("could not create a %ux%u texture (format %d): 0x%08X", w, h, (int)f, (unsigned)hr);
		return nullptr;
	}
	return t;
}

static void DoInit(const InitData* d)
{
	if (g_status != 0)
	{
		return;
	}
	g_status = -1;
	ID3D11Resource* r = (ID3D11Resource*)d->anyTexture;
	if (r == nullptr)
	{
		Log("init: no texture");
		return;
	}
	r->GetDevice(&g_device);
	g_device->GetImmediateContext(&g_ctx);

	const wchar_t* paths[1] = { d->dllDir };
	NVSDK_NGX_FeatureCommonInfo info = {};
	info.PathListInfo.Path = paths;
	info.PathListInfo.Length = 1;
	info.LoggingInfo.LoggingCallback = NgxLog;
	info.LoggingInfo.MinimumLoggingLevel = d->verboseLog ? NVSDK_NGX_LOGGING_LEVEL_VERBOSE : NVSDK_NGX_LOGGING_LEVEL_ON;
	info.LoggingInfo.DisableOtherLoggingSinks = true;

	// a fixed project id for the mod (a GUID, as NGX wants)
	NVSDK_NGX_Result res = NVSDK_NGX_D3D11_Init_with_ProjectID("b6f1d0a2-4c3e-4f7a-9d1b-2e8c5a7f3d10", NVSDK_NGX_ENGINE_TYPE_UNITY, "6000.0", d->dataDir, g_device, &info);
	if (NVSDK_NGX_FAILED(res))
	{
		Log("NGX init failed: 0x%08X (needs an NVIDIA RTX GPU and a recent driver)", (unsigned)res);
		return;
	}
	res = NVSDK_NGX_D3D11_GetCapabilityParameters(&g_params);
	if (NVSDK_NGX_FAILED(res) || g_params == nullptr)
	{
		Log("NGX capability query failed: 0x%08X", (unsigned)res);
		return;
	}
	int available = 0, needsDriver = 0;
	NVSDK_NGX_Parameter_GetI(g_params, NVSDK_NGX_Parameter_SuperSampling_Available, &available);
	NVSDK_NGX_Parameter_GetI(g_params, NVSDK_NGX_Parameter_SuperSampling_NeedsUpdatedDriver, &needsDriver);
	if (!available)
	{
		int initResult = 0;
		NVSDK_NGX_Parameter_GetI(g_params, NVSDK_NGX_Parameter_SuperSampling_FeatureInitResult, &initResult);
		Log("DLSS not available (driver update needed: %d, result 0x%08X)", needsDriver, (unsigned)initResult);
		return;
	}
	g_status = 1;
	Log("DLSS ready");
}

static bool EnsureEye(Eye& e, const EvalData* d, ID3D11Texture2D* color)
{
	D3D11_TEXTURE2D_DESC cd;
	color->GetDesc(&cd);
	DXGI_FORMAT f = Unorm(cd.Format);
	if (e.handle && e.rw == d->renderWidth && e.rh == d->renderHeight && e.ow == d->outWidth && e.oh == d->outHeight
		&& e.quality == d->quality && e.preset == d->preset && e.flags == d->flags && e.inFormat == f)
	{
		return true;
	}
	ReleaseEye(e);
	if (e.failures >= 3)
	{
		return false;
	}
	e.in = MakeTexture(d->renderWidth, d->renderHeight, f, false);
	e.out = MakeTexture(d->outWidth, d->outHeight, f, true);
	if (!e.in || !e.out)
	{
		e.failures++;
		ReleaseEye(e);
		return false;
	}
	e.inFormat = f;
	NVSDK_NGX_Parameter_SetUI(g_params, NVSDK_NGX_Parameter_CreationNodeMask, 1);
	NVSDK_NGX_Parameter_SetUI(g_params, NVSDK_NGX_Parameter_VisibilityNodeMask, 1);
	NVSDK_NGX_Parameter_SetUI(g_params, NVSDK_NGX_Parameter_Width, d->renderWidth);
	NVSDK_NGX_Parameter_SetUI(g_params, NVSDK_NGX_Parameter_Height, d->renderHeight);
	NVSDK_NGX_Parameter_SetUI(g_params, NVSDK_NGX_Parameter_OutWidth, d->outWidth);
	NVSDK_NGX_Parameter_SetUI(g_params, NVSDK_NGX_Parameter_OutHeight, d->outHeight);
	NVSDK_NGX_Parameter_SetI(g_params, NVSDK_NGX_Parameter_PerfQualityValue, d->quality);
	NVSDK_NGX_Parameter_SetI(g_params, NVSDK_NGX_Parameter_DLSS_Feature_Create_Flags, d->flags);
	NVSDK_NGX_Parameter_SetI(g_params, NVSDK_NGX_Parameter_DLSS_Enable_Output_Subrects, 0);
	const char* presetKeys[] = {
		NVSDK_NGX_Parameter_DLSS_Hint_Render_Preset_DLAA, NVSDK_NGX_Parameter_DLSS_Hint_Render_Preset_Quality,
		NVSDK_NGX_Parameter_DLSS_Hint_Render_Preset_Balanced, NVSDK_NGX_Parameter_DLSS_Hint_Render_Preset_Performance,
		NVSDK_NGX_Parameter_DLSS_Hint_Render_Preset_UltraPerformance, NVSDK_NGX_Parameter_DLSS_Hint_Render_Preset_UltraQuality };
	for (const char* k : presetKeys)
	{
		NVSDK_NGX_Parameter_SetUI(g_params, k, (unsigned)d->preset);
	}
	NVSDK_NGX_Result res = NVSDK_NGX_D3D11_CreateFeature(g_ctx, NVSDK_NGX_Feature_SuperSampling, g_params, &e.handle);
	if (NVSDK_NGX_FAILED(res) || e.handle == nullptr)
	{
		Log("eye %d: DLSS create failed: 0x%08X (%ux%u -> %ux%u, quality %d)", d->eye, (unsigned)res, d->renderWidth, d->renderHeight, d->outWidth, d->outHeight, d->quality);
		e.failures++;
		ReleaseEye(e);
		return false;
	}
	e.rw = d->renderWidth;
	e.rh = d->renderHeight;
	e.ow = d->outWidth;
	e.oh = d->outHeight;
	e.quality = d->quality;
	e.preset = d->preset;
	e.flags = d->flags;
	Log("eye %d: DLSS %ux%u -> %ux%u, quality %d, preset %d, flags 0x%X, colour format %d", d->eye, e.rw, e.rh, e.ow, e.oh, e.quality, e.preset, e.flags, (int)cd.Format);
	return true;
}

static void DoEvaluate(const EvalData* d)
{
	if (g_status != 1 || d == nullptr || d->eye < 0 || d->eye > 1 || !d->color || !d->depth || !d->motion)
	{
		return;
	}
	Eye& e = g_eyes[d->eye];
	ID3D11Texture2D* color = (ID3D11Texture2D*)d->color;
	if (!EnsureEye(e, d, color))
	{
		return;
	}
	// the eye texture (render size) is the input
	g_ctx->CopyResource(e.in, color);

	NVSDK_NGX_D3D11_DLSS_Eval_Params p = {};
	p.Feature.pInColor = e.in;
	p.Feature.pInOutput = e.out;
	p.pInDepth = (ID3D11Resource*)d->depth;
	p.pInMotionVectors = (ID3D11Resource*)d->motion;
	p.InJitterOffsetX = d->jitterX;
	p.InJitterOffsetY = d->jitterY;
	p.InRenderSubrectDimensions.Width = d->renderWidth;
	p.InRenderSubrectDimensions.Height = d->renderHeight;
	p.InReset = d->reset;
	p.InMVScaleX = d->mvScaleX;
	p.InMVScaleY = d->mvScaleY;
	NVSDK_NGX_Result res = NGX_D3D11_EVALUATE_DLSS_EXT(g_ctx, e.handle, g_params, &p);
	if (NVSDK_NGX_FAILED(res))
	{
		if (e.failures++ < 5)
		{
			Log("eye %d: DLSS evaluate failed: 0x%08X", d->eye, (unsigned)res);
		}
		return;
	}
	if (d->output)
	{
		g_ctx->CopyResource((ID3D11Resource*)d->output, e.out);
	}
	else if (d->outWidth == d->renderWidth && d->outHeight == d->renderHeight)
	{
		g_ctx->CopyResource(color, e.out);
	}
}

static void DoShutdown()
{
	for (Eye& e : g_eyes)
	{
		ReleaseEye(e);
		e.failures = 0;
	}
	if (g_status == 1 || g_params)
	{
		if (g_params)
		{
			NVSDK_NGX_D3D11_DestroyParameters(g_params);
			g_params = nullptr;
		}
		NVSDK_NGX_D3D11_Shutdown1(g_device);
	}
	Release(g_ctx);
	Release(g_device);
	g_status = 0;
}

// ---- Composite (event 4): no NGX, its own device pointer taken from the target texture ----

struct CompositeData
{
	void* over;  // the UI picture, premultiplied alpha (R8G8B8A8, sRGB)
	void* dst;   // the eye picture to draw over (same size)
	int flipY;   // 1: dst is upside down relative to over
	int pad;
};

static ID3D11Device* c_dev = nullptr;
static ID3D11VertexShader* c_vs = nullptr;
static ID3D11PixelShader* c_ps = nullptr;
static ID3D11BlendState* c_blend = nullptr;
static ID3D11RasterizerState* c_rs = nullptr;
static ID3D11DepthStencilState* c_ds = nullptr;
static ID3D11Buffer* c_cb = nullptr;
static bool c_failed = false;

struct ViewCache { void* tex; ID3D11View* view; };
static ViewCache c_srv[4] = {};
static ViewCache c_rtv[4] = {};

static const char* kCompositeHlsl = R"(
Texture2D<float4> over : register(t0);
cbuffer C : register(b0) { int flipY; int height; int2 pad; };
float4 vs(uint id : SV_VertexID) : SV_Position
{
	float2 p = float2((id << 1) & 2, id & 2);
	return float4(p * float2(2, -2) + float2(-1, 1), 0, 1);
}
float4 ps(float4 pos : SV_Position) : SV_Target
{
	int2 p = int2(pos.xy);
	if (flipY != 0) p.y = height - 1 - p.y;
	return over.Load(int3(p, 0));
}
)";

static DXGI_FORMAT Srgb(DXGI_FORMAT f)
{
	switch (f)
	{
	case DXGI_FORMAT_R8G8B8A8_TYPELESS:
	case DXGI_FORMAT_R8G8B8A8_UNORM:
	case DXGI_FORMAT_R8G8B8A8_UNORM_SRGB:
		return DXGI_FORMAT_R8G8B8A8_UNORM_SRGB;
	case DXGI_FORMAT_B8G8R8A8_TYPELESS:
	case DXGI_FORMAT_B8G8R8A8_UNORM:
	case DXGI_FORMAT_B8G8R8A8_UNORM_SRGB:
		return DXGI_FORMAT_B8G8R8A8_UNORM_SRGB;
	default:
		return f;
	}
}

static void ReleaseComposite()
{
	for (auto& v : c_srv) { Release(v.view); v.tex = nullptr; }
	for (auto& v : c_rtv) { Release(v.view); v.tex = nullptr; }
	Release(c_vs); Release(c_ps); Release(c_blend); Release(c_rs); Release(c_ds); Release(c_cb);
	Release(c_dev);
}

static bool CompositeSetup(ID3D11Texture2D* any)
{
	if (c_failed)
	{
		return false;
	}
	if (c_dev)
	{
		return true;
	}
	c_failed = true;
	any->GetDevice(&c_dev);
	ID3DBlob* vsb = nullptr; ID3DBlob* psb = nullptr; ID3DBlob* err = nullptr;
	size_t len = strlen(kCompositeHlsl);
	if (FAILED(D3DCompile(kCompositeHlsl, len, "composite", nullptr, nullptr, "vs", "vs_4_0", D3DCOMPILE_OPTIMIZATION_LEVEL3, 0, &vsb, &err)) ||
		FAILED(D3DCompile(kCompositeHlsl, len, "composite", nullptr, nullptr, "ps", "ps_4_0", D3DCOMPILE_OPTIMIZATION_LEVEL3, 0, &psb, &err)))
	{
		Log("UI composite: shader compile failed: %s", err ? (const char*)err->GetBufferPointer() : "?");
		Release(err); Release(vsb); Release(psb);
		ReleaseComposite();
		return false;
	}
	c_dev->CreateVertexShader(vsb->GetBufferPointer(), vsb->GetBufferSize(), nullptr, &c_vs);
	c_dev->CreatePixelShader(psb->GetBufferPointer(), psb->GetBufferSize(), nullptr, &c_ps);
	Release(vsb); Release(psb);
	D3D11_BLEND_DESC b = {};
	b.RenderTarget[0].BlendEnable = TRUE;
	b.RenderTarget[0].SrcBlend = D3D11_BLEND_ONE;
	b.RenderTarget[0].DestBlend = D3D11_BLEND_INV_SRC_ALPHA;
	b.RenderTarget[0].BlendOp = D3D11_BLEND_OP_ADD;
	b.RenderTarget[0].SrcBlendAlpha = D3D11_BLEND_ZERO;
	b.RenderTarget[0].DestBlendAlpha = D3D11_BLEND_ONE;
	b.RenderTarget[0].BlendOpAlpha = D3D11_BLEND_OP_ADD;
	b.RenderTarget[0].RenderTargetWriteMask = D3D11_COLOR_WRITE_ENABLE_ALL;
	c_dev->CreateBlendState(&b, &c_blend);
	D3D11_RASTERIZER_DESC r = {};
	r.FillMode = D3D11_FILL_SOLID;
	r.CullMode = D3D11_CULL_NONE;
	r.DepthClipEnable = TRUE;
	c_dev->CreateRasterizerState(&r, &c_rs);
	D3D11_DEPTH_STENCIL_DESC ds = {};
	ds.DepthEnable = FALSE;
	ds.StencilEnable = FALSE;
	c_dev->CreateDepthStencilState(&ds, &c_ds);
	D3D11_BUFFER_DESC cb = {};
	cb.ByteWidth = 16;
	cb.Usage = D3D11_USAGE_DEFAULT;
	cb.BindFlags = D3D11_BIND_CONSTANT_BUFFER;
	c_dev->CreateBuffer(&cb, nullptr, &c_cb);
	if (!c_vs || !c_ps || !c_blend || !c_rs || !c_ds || !c_cb)
	{
		Log("UI composite: could not create its D3D11 objects");
		ReleaseComposite();
		return false;
	}
	c_failed = false;
	Log("UI composite ready");
	return true;
}

// a view of tex from the little cache (textures are few and long-lived: the eye and UI textures)
static ID3D11View* CachedView(ViewCache* cache, ID3D11Texture2D* tex, bool rtv)
{
	for (int i = 0; i < 4; i++)
	{
		if (cache[i].tex == tex && cache[i].view)
		{
			return cache[i].view;
		}
	}
	D3D11_TEXTURE2D_DESC d;
	tex->GetDesc(&d);
	ID3D11View* v = nullptr;
	if (rtv)
	{
		D3D11_RENDER_TARGET_VIEW_DESC rd = {};
		rd.Format = Srgb(d.Format);
		rd.ViewDimension = D3D11_RTV_DIMENSION_TEXTURE2D;
		ID3D11RenderTargetView* p = nullptr;
		if (FAILED(c_dev->CreateRenderTargetView(tex, &rd, &p))) return nullptr;
		v = p;
	}
	else
	{
		D3D11_SHADER_RESOURCE_VIEW_DESC sd = {};
		sd.Format = Srgb(d.Format);
		sd.ViewDimension = D3D11_SRV_DIMENSION_TEXTURE2D;
		sd.Texture2D.MipLevels = 1;
		ID3D11ShaderResourceView* p = nullptr;
		if (FAILED(c_dev->CreateShaderResourceView(tex, &sd, &p))) return nullptr;
		v = p;
	}
	// replace the oldest slot (round-robin); a texture that was released frees its slot this way too
	static int next[2] = {};
	int& n = next[rtv ? 1 : 0];
	Release(cache[n].view);
	cache[n].tex = tex;
	cache[n].view = v;
	n = (n + 1) % 4;
	return v;
}

static void DoComposite(const CompositeData* d)
{
	ID3D11Texture2D* over = (ID3D11Texture2D*)d->over;
	ID3D11Texture2D* dst = (ID3D11Texture2D*)d->dst;
	if (!over || !dst || !CompositeSetup(dst))
	{
		return;
	}
	D3D11_TEXTURE2D_DESC od, dd;
	over->GetDesc(&od);
	dst->GetDesc(&dd);
	if (od.Width != dd.Width || od.Height != dd.Height || dd.SampleDesc.Count != 1 || od.SampleDesc.Count != 1)
	{
		static int warned = 0;
		if (warned++ < 3) Log("UI composite: textures don't match (%ux%u x%u, %ux%u x%u)", od.Width, od.Height, od.SampleDesc.Count, dd.Width, dd.Height, dd.SampleDesc.Count);
		return;
	}
	ID3D11ShaderResourceView* srv = (ID3D11ShaderResourceView*)CachedView(c_srv, over, false);
	ID3D11RenderTargetView* rtv = (ID3D11RenderTargetView*)CachedView(c_rtv, dst, true);
	if (!srv || !rtv)
	{
		static int warned2 = 0;
		if (warned2++ < 3) Log("UI composite: could not make views (formats %d, %d)", (int)od.Format, (int)dd.Format);
		return;
	}
	ID3D11DeviceContext* ctx = nullptr;
	c_dev->GetImmediateContext(&ctx);
	int cbData[4] = { d->flipY, (int)dd.Height, 0, 0 };
	ctx->UpdateSubresource(c_cb, 0, nullptr, cbData, 0, 0);
	ctx->OMSetRenderTargets(1, &rtv, nullptr);
	float f[4] = { 0, 0, 0, 0 };
	ctx->OMSetBlendState(c_blend, f, 0xffffffff);
	ctx->OMSetDepthStencilState(c_ds, 0);
	D3D11_VIEWPORT vp = { 0, 0, (float)dd.Width, (float)dd.Height, 0, 1 };
	ctx->RSSetViewports(1, &vp);
	ctx->RSSetState(c_rs);
	ctx->IASetInputLayout(nullptr);
	ctx->IASetVertexBuffers(0, 0, nullptr, nullptr, nullptr);
	ctx->IASetPrimitiveTopology(D3D11_PRIMITIVE_TOPOLOGY_TRIANGLELIST);
	ctx->VSSetShader(c_vs, nullptr, 0);
	ctx->GSSetShader(nullptr, nullptr, 0);
	ctx->HSSetShader(nullptr, nullptr, 0);
	ctx->DSSetShader(nullptr, nullptr, 0);
	ctx->PSSetShader(c_ps, nullptr, 0);
	ctx->PSSetShaderResources(0, 1, &srv);
	ctx->PSSetConstantBuffers(0, 1, &c_cb);
	ctx->Draw(3, 0);
	ID3D11ShaderResourceView* none = nullptr;
	ctx->PSSetShaderResources(0, 1, &none);
	ctx->OMSetRenderTargets(0, nullptr, nullptr);
	ctx->Release();
}

// ---- SaveDepth (event 5) / UiTarget (event 6) ----

struct SaveDepthData
{
	void* src;  // the eye's depth texture (URP's, at the eye's drawing size)
	int eye;
	int pad;
};

struct UiTargetData
{
	void* color;  // the UI picture (cleared to transparent)
	void* depth;  // its depth buffer (Unity's native depth pointer: the texture, or a depth-stencil view)
	int eye;
	int useDepth; // 0: cleared to far only
};

static ID3D11Texture2D* d_saved[2] = {};
static ID3D11ShaderResourceView* d_savedSrv[2] = {};
static int d_savedFrame[2] = { -1, -1 };
static int d_frame = 0;
static ID3D11VertexShader* d_vs = nullptr;
static ID3D11PixelShader* d_ps = nullptr;
static ID3D11DepthStencilState* d_ds = nullptr;
static ID3D11Buffer* d_cb = nullptr;
static bool d_failed = false;
static ViewCache d_dsv[4] = {};

static const char* kDepthHlsl = R"(
Texture2D<float> world : register(t0);
cbuffer C : register(b0) { float2 scale; int2 pad; };
float4 vs(uint id : SV_VertexID) : SV_Position
{
	float2 p = float2((id << 1) & 2, id & 2);
	return float4(p * float2(2, -2) + float2(-1, 1), 0, 1);
}
float ps(float4 pos : SV_Position) : SV_Depth
{
	return world.Load(int3(int2(pos.xy * scale), 0));
}
)";

static DXGI_FORMAT DepthTypeless(DXGI_FORMAT f)
{
	switch (f)
	{
	case DXGI_FORMAT_D24_UNORM_S8_UINT: case DXGI_FORMAT_R24G8_TYPELESS: return DXGI_FORMAT_R24G8_TYPELESS;
	case DXGI_FORMAT_D32_FLOAT_S8X24_UINT: case DXGI_FORMAT_R32G8X24_TYPELESS: return DXGI_FORMAT_R32G8X24_TYPELESS;
	case DXGI_FORMAT_D32_FLOAT: case DXGI_FORMAT_R32_TYPELESS: case DXGI_FORMAT_R32_FLOAT: return DXGI_FORMAT_R32_TYPELESS;
	case DXGI_FORMAT_D16_UNORM: case DXGI_FORMAT_R16_TYPELESS: case DXGI_FORMAT_R16_UNORM: return DXGI_FORMAT_R16_TYPELESS;
	default: return DXGI_FORMAT_UNKNOWN;
	}
}

static DXGI_FORMAT DepthRead(DXGI_FORMAT typeless)
{
	switch (typeless)
	{
	case DXGI_FORMAT_R24G8_TYPELESS: return DXGI_FORMAT_R24_UNORM_X8_TYPELESS;
	case DXGI_FORMAT_R32G8X24_TYPELESS: return DXGI_FORMAT_R32_FLOAT_X8X24_TYPELESS;
	case DXGI_FORMAT_R32_TYPELESS: return DXGI_FORMAT_R32_FLOAT;
	case DXGI_FORMAT_R16_TYPELESS: return DXGI_FORMAT_R16_UNORM;
	default: return DXGI_FORMAT_UNKNOWN;
	}
}

static DXGI_FORMAT DepthWrite(DXGI_FORMAT typeless)
{
	switch (typeless)
	{
	case DXGI_FORMAT_R24G8_TYPELESS: return DXGI_FORMAT_D24_UNORM_S8_UINT;
	case DXGI_FORMAT_R32G8X24_TYPELESS: return DXGI_FORMAT_D32_FLOAT_S8X24_UINT;
	case DXGI_FORMAT_R32_TYPELESS: return DXGI_FORMAT_D32_FLOAT;
	case DXGI_FORMAT_R16_TYPELESS: return DXGI_FORMAT_D16_UNORM;
	default: return DXGI_FORMAT_UNKNOWN;
	}
}

static bool DepthSetup()
{
	if (d_failed) return false;
	if (d_vs) return true;
	d_failed = true;
	ID3DBlob* vsb = nullptr; ID3DBlob* psb = nullptr; ID3DBlob* err = nullptr;
	size_t len = strlen(kDepthHlsl);
	if (FAILED(D3DCompile(kDepthHlsl, len, "uidepth", nullptr, nullptr, "vs", "vs_4_0", D3DCOMPILE_OPTIMIZATION_LEVEL3, 0, &vsb, &err)) ||
		FAILED(D3DCompile(kDepthHlsl, len, "uidepth", nullptr, nullptr, "ps", "ps_4_0", D3DCOMPILE_OPTIMIZATION_LEVEL3, 0, &psb, &err)))
	{
		Log("UI depth: shader compile failed: %s", err ? (const char*)err->GetBufferPointer() : "?");
		Release(err); Release(vsb); Release(psb);
		return false;
	}
	c_dev->CreateVertexShader(vsb->GetBufferPointer(), vsb->GetBufferSize(), nullptr, &d_vs);
	c_dev->CreatePixelShader(psb->GetBufferPointer(), psb->GetBufferSize(), nullptr, &d_ps);
	Release(vsb); Release(psb);
	D3D11_DEPTH_STENCIL_DESC ds = {};
	ds.DepthEnable = TRUE;
	ds.DepthWriteMask = D3D11_DEPTH_WRITE_MASK_ALL;
	ds.DepthFunc = D3D11_COMPARISON_ALWAYS;
	ds.StencilEnable = FALSE;
	c_dev->CreateDepthStencilState(&ds, &d_ds);
	D3D11_BUFFER_DESC cb = {};
	cb.ByteWidth = 16;
	cb.Usage = D3D11_USAGE_DEFAULT;
	cb.BindFlags = D3D11_BIND_CONSTANT_BUFFER;
	c_dev->CreateBuffer(&cb, nullptr, &d_cb);
	if (!d_vs || !d_ps || !d_ds || !d_cb)
	{
		Log("UI depth: could not create its D3D11 objects");
		return false;
	}
	d_failed = false;
	Log("UI depth ready");
	return true;
}

static void DoSaveDepth(const SaveDepthData* d)
{
	ID3D11Texture2D* src = (ID3D11Texture2D*)d->src;
	int e = d->eye;
	if (!src || e < 0 || e > 1 || !CompositeSetup(src))
	{
		return;
	}
	D3D11_TEXTURE2D_DESC sd;
	src->GetDesc(&sd);
	DXGI_FORMAT tl = DepthTypeless(sd.Format);
	if (tl == DXGI_FORMAT_UNKNOWN || sd.SampleDesc.Count != 1)
	{
		static int warned = 0;
		if (warned++ < 3) Log("UI depth: the eye's depth can't be kept (format %d, %u samples)", (int)sd.Format, sd.SampleDesc.Count);
		return;
	}
	if (d_saved[e])
	{
		D3D11_TEXTURE2D_DESC have;
		d_saved[e]->GetDesc(&have);
		if (have.Width != sd.Width || have.Height != sd.Height || have.Format != tl)
		{
			Release(d_savedSrv[e]);
			Release(d_saved[e]);
		}
	}
	if (!d_saved[e])
	{
		D3D11_TEXTURE2D_DESC nd = sd;
		nd.Format = tl;
		nd.MipLevels = 1;
		nd.ArraySize = 1;
		nd.Usage = D3D11_USAGE_DEFAULT;
		nd.BindFlags = D3D11_BIND_SHADER_RESOURCE;
		nd.CPUAccessFlags = 0;
		nd.MiscFlags = 0;
		if (FAILED(c_dev->CreateTexture2D(&nd, nullptr, &d_saved[e])))
		{
			Log("UI depth: could not make the depth copy (%ux%u, format %d)", sd.Width, sd.Height, (int)tl);
			return;
		}
		D3D11_SHADER_RESOURCE_VIEW_DESC vd = {};
		vd.Format = DepthRead(tl);
		vd.ViewDimension = D3D11_SRV_DIMENSION_TEXTURE2D;
		vd.Texture2D.MipLevels = 1;
		if (FAILED(c_dev->CreateShaderResourceView(d_saved[e], &vd, &d_savedSrv[e])))
		{
			Log("UI depth: could not read the depth copy (format %d)", (int)vd.Format);
			Release(d_saved[e]);
			return;
		}
		Log("UI depth: keeping eye %d's depth (%ux%u, format %d)", e, sd.Width, sd.Height, (int)sd.Format);
	}
	ID3D11DeviceContext* ctx = nullptr;
	c_dev->GetImmediateContext(&ctx);
	if (sd.MipLevels == 1 && sd.ArraySize == 1)
	{
		ctx->CopyResource(d_saved[e], src);
	}
	else
	{
		ctx->CopySubresourceRegion(d_saved[e], 0, 0, 0, 0, src, 0, nullptr);
	}
	ctx->Release();
	d_savedFrame[e] = ++d_frame;
}

// the depth-stencil view of Unity's depth pointer (a texture, or already a view)
static ID3D11DepthStencilView* UiDsv(void* p)
{
	for (int i = 0; i < 4; i++)
	{
		if (d_dsv[i].tex == p && d_dsv[i].view)
		{
			return (ID3D11DepthStencilView*)d_dsv[i].view;
		}
	}
	IUnknown* u = (IUnknown*)p;
	ID3D11DepthStencilView* v = nullptr;
	ID3D11Texture2D* tex = nullptr;
	if (SUCCEEDED(u->QueryInterface(__uuidof(ID3D11DepthStencilView), (void**)&v)))
	{
		// a view already: kept with our reference
	}
	else if (SUCCEEDED(u->QueryInterface(__uuidof(ID3D11Texture2D), (void**)&tex)))
	{
		D3D11_TEXTURE2D_DESC td;
		tex->GetDesc(&td);
		D3D11_DEPTH_STENCIL_VIEW_DESC dd = {};
		dd.Format = DepthWrite(DepthTypeless(td.Format));
		dd.ViewDimension = D3D11_DSV_DIMENSION_TEXTURE2D;
		if (dd.Format == DXGI_FORMAT_UNKNOWN || FAILED(c_dev->CreateDepthStencilView(tex, &dd, &v)))
		{
			Log("UI depth: no depth view for the UI picture (format %d)", (int)td.Format);
			v = nullptr;
		}
		tex->Release();
	}
	if (!v)
	{
		return nullptr;
	}
	static int next = 0;
	Release(d_dsv[next].view);
	d_dsv[next].tex = p;
	d_dsv[next].view = v;
	next = (next + 1) % 4;
	return v;
}

static void DoUiTarget(const UiTargetData* d)
{
	ID3D11Texture2D* color = (ID3D11Texture2D*)d->color;
	if (!color || !d->depth || !CompositeSetup(color))
	{
		return;
	}
	ID3D11RenderTargetView* rtv = (ID3D11RenderTargetView*)CachedView(c_rtv, color, true);
	ID3D11DepthStencilView* dsv = UiDsv(d->depth);
	if (!rtv || !dsv)
	{
		static int warned = 0;
		if (warned++ < 3) Log("UI depth: the UI picture's views are missing (colour %p, depth %p)", (void*)rtv, (void*)dsv);
		return;
	}
	ID3D11DeviceContext* ctx = nullptr;
	c_dev->GetImmediateContext(&ctx);
	float clear[4] = { 0, 0, 0, 0 };
	ctx->ClearRenderTargetView(rtv, clear);
	// reversed depth (Unity on D3D11): 0 is far
	ctx->ClearDepthStencilView(dsv, D3D11_CLEAR_DEPTH | D3D11_CLEAR_STENCIL, 0.0f, 0);
	int e = d->eye;
	if (d->useDepth && e >= 0 && e <= 1 && d_savedSrv[e] && DepthSetup())
	{
		D3D11_TEXTURE2D_DESC cd, wd;
		color->GetDesc(&cd);
		d_saved[e]->GetDesc(&wd);
		float cbData[4] = { (float)wd.Width / (float)cd.Width, (float)wd.Height / (float)cd.Height, 0, 0 };
		ctx->UpdateSubresource(d_cb, 0, nullptr, cbData, 0, 0);
		ctx->OMSetRenderTargets(0, nullptr, dsv);
		ctx->OMSetDepthStencilState(d_ds, 0);
		float f[4] = { 0, 0, 0, 0 };
		ctx->OMSetBlendState(nullptr, f, 0xffffffff);
		D3D11_VIEWPORT vp = { 0, 0, (float)cd.Width, (float)cd.Height, 0, 1 };
		ctx->RSSetViewports(1, &vp);
		ctx->RSSetState(c_rs);
		ctx->IASetInputLayout(nullptr);
		ctx->IASetVertexBuffers(0, 0, nullptr, nullptr, nullptr);
		ctx->IASetPrimitiveTopology(D3D11_PRIMITIVE_TOPOLOGY_TRIANGLELIST);
		ctx->VSSetShader(d_vs, nullptr, 0);
		ctx->GSSetShader(nullptr, nullptr, 0);
		ctx->HSSetShader(nullptr, nullptr, 0);
		ctx->DSSetShader(nullptr, nullptr, 0);
		ctx->PSSetShader(d_ps, nullptr, 0);
		ctx->PSSetShaderResources(0, 1, &d_savedSrv[e]);
		ctx->PSSetConstantBuffers(0, 1, &d_cb);
		ctx->Draw(3, 0);
		ID3D11ShaderResourceView* none = nullptr;
		ctx->PSSetShaderResources(0, 1, &none);
		ctx->OMSetRenderTargets(0, nullptr, nullptr);
	}
	ctx->Release();
}

static void __stdcall OnRenderEvent(int eventId, void* data)
{
	__try
	{
		switch (eventId)
		{
		case 1: DoInit((const InitData*)data); break;
		case 2: DoEvaluate((const EvalData*)data); break;
		case 3: DoShutdown(); break;
		case 4: DoComposite((const CompositeData*)data); break;
		case 5: DoSaveDepth((const SaveDepthData*)data); break;
		case 6: DoUiTarget((const UiTargetData*)data); break;
		}
	}
	__except (EXCEPTION_EXECUTE_HANDLER)
	{
		if (eventId == 5 || eventId == 6)
		{
			d_failed = true;
			Log("crash in the UI depth (0x%08X) - UI depth switched off", (unsigned)GetExceptionCode());
			return;
		}
		if (eventId == 4)
		{
			c_failed = true;
			Log("crash in the UI composite (0x%08X) - UI composite switched off", (unsigned)GetExceptionCode());
			return;
		}
		g_status = -1;
		Log("crash in render event %d (0x%08X) - DLSS switched off", eventId, (unsigned)GetExceptionCode());
	}
}

EXPORT void* DDV_DLSS_GetRenderEventFunc()
{
	return (void*)&OnRenderEvent;
}

EXPORT int DDV_DLSS_EvalDataSize() { return (int)sizeof(EvalData); }
EXPORT int DDV_DLSS_InitDataSize() { return (int)sizeof(InitData); }
EXPORT int DDV_DLSS_CompositeDataSize() { return (int)sizeof(CompositeData); }
EXPORT int DDV_DLSS_SaveDepthDataSize() { return (int)sizeof(SaveDepthData); }
EXPORT int DDV_DLSS_UiTargetDataSize() { return (int)sizeof(UiTargetData); }
// 1 when the UI depth works (its shader and objects made, not crashed), 0 not yet, -1 failed
EXPORT int DDV_DLSS_UiDepthStatus() { return d_failed ? -1 : (d_vs ? 1 : 0); }
