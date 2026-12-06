// SPDX-License-Identifier: MIT
// SPDX-FileCopyrightText: 2026 GifBolt Contributors

#include "D3D9ExTexture.h"
#include "D3D9ExSync.h"
#include "DebugLog.h"
#include "PixelConversion.h"

#ifdef _WIN32

#include <windows.h>
#include <d3d9.h>
#include <wrl/client.h>
#include <algorithm>
#include <cstring>
#include <stdexcept>
#include <memory>
#include <optional>

using Microsoft::WRL::ComPtr;

namespace GifBolt
{
namespace Renderer
{

namespace
{
/// Copies tightly packed BGRA rows into a CPU-lockable surface, honouring its pitch.
HRESULT FillSurface(IDirect3DSurface9* lockable, const uint8_t* src, uint32_t width, uint32_t height)
{
    D3DLOCKED_RECT locked = {};
    HRESULT hr = lockable->LockRect(&locked, nullptr, 0);
    if (FAILED(hr))
    {
        return hr;
    }
    uint8_t* dest = reinterpret_cast<uint8_t*>(locked.pBits);
    for (uint32_t y = 0; y < height; y++)
    {
        std::memcpy(dest + y * locked.Pitch, src + y * width * 4, width * 4);
    }
    lockable->UnlockRect();
    return S_OK;
}

/// Fills a lockable surface, then pushes it to its GPU surface.
template <typename Device>
HRESULT UploadToSurface(Device* device, IDirect3DSurface9* lockable, IDirect3DSurface9* gpu,
                        const uint8_t* src, uint32_t width, uint32_t height)
{
    HRESULT hr = FillSurface(lockable, src, width, height);
    return FAILED(hr) ? hr : device->UpdateSurface(lockable, nullptr, gpu, nullptr);
}
}  // namespace

struct D3D9ExTexture::Impl
{
    uint32_t width;
    uint32_t height;
    uint32_t frameCounter = 0;  // Track frame number for debugging
    ComPtr<IDirect3DTexture9> d3d9Texture;        // Primary texture (on GPU)
    ComPtr<IDirect3DTexture9> d3d9TextureAlt;     // Alternate texture for double-buffering
    ComPtr<IDirect3DSurface9> d3d9Surface;        // Primary surface (currently displayed by D3DImage)
    ComPtr<IDirect3DSurface9> d3d9SurfaceAlt;     // Alternate surface (being updated)
    ComPtr<IDirect3DSurface9> lockableSurface;    // CPU-lockable surface
    ComPtr<IDirect3DSurface9> lockableSurfaceAlt; // Alternate CPU-lockable surface
    bool displayingAlt = false;  // Whether we're currently displaying the alt surface
    HANDLE sharedHandle;
    HANDLE sharedHandleAlt;
    ComPtr<IDirect3DQuery9> query;  // One event query, reused by every upload
    bool pending = false;           // An upload into the non-displayed surface is issued but not confirmed
    std::optional<HRESULT> forcedQueryResult;  // Tests only: replaces what GetData reports

    static constexpr DWORD kInitialWaitMs = 100;  // Bound for the upload done in the constructor
    static constexpr DWORD kFastWaitMs = 2;       // How long Update waits for its own upload
    static constexpr DWORD kPendingWaitMs = 4;    // How long Update waits for the previous, unconfirmed upload

    /// GetData adapter so tests can force S_FALSE / an error without a GPU.
    struct QueryView
    {
        Impl* impl;
        HRESULT GetData(void* data, DWORD size, DWORD flags)
        {
            return impl->forcedQueryResult ? *impl->forcedQueryResult
                                           : impl->query->GetData(data, size, flags);
        }
    };

    WaitResult WaitQuery(DWORD timeoutMs)
    {
        QueryView view{this};
        return WaitForEventQuery(&view, timeoutMs);
    }

    /// Confirms the pending upload (bounded). Only a confirmed upload swaps the displayed surface.
    WaitResult ResolvePending(DWORD timeoutMs)
    {
        if (!pending)
        {
            return WaitResult::Done;
        }
        const WaitResult result = WaitQuery(timeoutMs);
        if (result == WaitResult::Done)
        {
            displayingAlt = !displayingAlt;
            pending = false;
        }
        else if (result == WaitResult::Failed)
        {
            // The target surface content is unknown but it is not the displayed one: keep showing the
            // old surface; the next upload overwrites the target.
            pending = false;
        }
        return result;
    }

    Impl(void* d3d9Device, uint32_t w, uint32_t h, const void* initialData, size_t initialDataSize)
        : width(w), height(h), sharedHandle(nullptr), sharedHandleAlt(nullptr), displayingAlt(false)
    {
        IDirect3DDevice9Ex* device = static_cast<IDirect3DDevice9Ex*>(d3d9Device);

        // Create main texture (on GPU for rendering)
        HRESULT hr = device->CreateTexture(width, height, 1, D3DUSAGE_RENDERTARGET,
                                          D3DFMT_A8R8G8B8, D3DPOOL_DEFAULT, &d3d9Texture, &sharedHandle);

        if (FAILED(hr))
        {
            throw std::runtime_error("Failed to create D3D9Ex texture");
        }

        // Get surface from texture to use as D3DImage back buffer
        hr = d3d9Texture->GetSurfaceLevel(0, &d3d9Surface);
        if (FAILED(hr))
        {
            throw std::runtime_error("Failed to get surface from texture");
        }

        // Create alternate texture for double-buffering GPU surfaces
        hr = device->CreateTexture(width, height, 1, D3DUSAGE_RENDERTARGET,
                                   D3DFMT_A8R8G8B8, D3DPOOL_DEFAULT, &d3d9TextureAlt, &sharedHandleAlt);
        if (FAILED(hr))
        {
            throw std::runtime_error("Failed to create alternate D3D9Ex texture");
        }

        // Get surface from alternate texture
        hr = d3d9TextureAlt->GetSurfaceLevel(0, &d3d9SurfaceAlt);
        if (FAILED(hr))
        {
            throw std::runtime_error("Failed to get surface from alternate texture");
        }

        // Create separate lockable offscreen surface for CPU pixel upload
        hr = device->CreateOffscreenPlainSurface(width, height, D3DFMT_A8R8G8B8,
                                                  D3DPOOL_SYSTEMMEM, &lockableSurface, nullptr);
        if (FAILED(hr))
        {
            throw std::runtime_error("Failed to create lockable surface");
        }

        // Create alternate lockable surface for double-buffering
        hr = device->CreateOffscreenPlainSurface(width, height, D3DFMT_A8R8G8B8,
                                                  D3DPOOL_SYSTEMMEM, &lockableSurfaceAlt, nullptr);
        if (FAILED(hr))
        {
            throw std::runtime_error("Failed to create alternate lockable surface");
        }

        hr = device->CreateQuery(D3DQUERYTYPE_EVENT, &query);
        if (FAILED(hr) || !query)
        {
            throw std::runtime_error("Failed to create event query");
        }

        // Initialize with data if provided
        if (initialData && initialDataSize > 0)
        {
            // initialData is already BGRA premultiplied from GetFramePixelsBGRA32Premultiplied

            // Upload to both surfaces for consistent state
            const uint8_t* src = reinterpret_cast<const uint8_t*>(initialData);
            hr = UploadToSurface(device, lockableSurface.Get(), d3d9Surface.Get(), src, width, height);
            if (SUCCEEDED(hr))
            {
                hr = UploadToSurface(device, lockableSurfaceAlt.Get(), d3d9SurfaceAlt.Get(), src, width, height);
            }
            if (FAILED(hr))
            {
                throw std::runtime_error("Failed to upload initial pixels");
            }

            // The texture must not be handed out before the GPU finished the uploads (bounded wait).
            query->Issue(D3DISSUE_END);
            if (WaitQuery(kInitialWaitMs) != WaitResult::Done)
            {
                throw std::runtime_error("Initial upload did not complete in time");
            }
        }
    }
};

D3D9ExTexture::D3D9ExTexture(void* d3d9Device, uint32_t width, uint32_t height,
                             const void* initialData, size_t initialDataSize)
    : _impl(std::make_unique<Impl>(d3d9Device, width, height, initialData, initialDataSize))
{
}

D3D9ExTexture::~D3D9ExTexture() = default;

uint32_t D3D9ExTexture::GetWidth() const
{
    return _impl->width;
}

uint32_t D3D9ExTexture::GetHeight() const
{
    return _impl->height;
}

PixelFormats::Format D3D9ExTexture::GetFormat() const
{
    return PixelFormats::Format::R8G8B8A8_UNORM;
}

bool D3D9ExTexture::Update(const void* data, size_t dataSize)
{
    if (!data || dataSize == 0 || !_impl)
    {
        return false;
    }

    // Determine which surfaces to update (the ones NOT currently being displayed)
    IDirect3DSurface9* updateLockable = _impl->displayingAlt ? _impl->lockableSurface.Get() : _impl->lockableSurfaceAlt.Get();
    IDirect3DSurface9* updateGPUSurface = _impl->displayingAlt ? _impl->d3d9Surface.Get() : _impl->d3d9SurfaceAlt.Get();


    if (!updateLockable || !updateGPUSurface)
    {
        return false;
    }

    // data is already BGRA premultiplied from GetFramePixelsBGRA32Premultiplied
    const size_t bufferSize = _impl->width * _impl->height * 4;
    if (dataSize < bufferSize)
    {
        return false;
    }

    // The previous upload must be confirmed before its surfaces are touched again: drop this frame
    // (the caller shows the one still displayed) when the GPU is still busy with it.
    if (_impl->ResolvePending(Impl::kPendingWaitMs) == WaitResult::Timeout)
    {
        return false;
    }

    // Targets depend on displayingAlt, which ResolvePending may have just flipped.
    updateLockable = _impl->displayingAlt ? _impl->lockableSurface.Get() : _impl->lockableSurfaceAlt.Get();
    updateGPUSurface = _impl->displayingAlt ? _impl->d3d9Surface.Get() : _impl->d3d9SurfaceAlt.Get();

    // Lock the update lockable surface (render target surfaces cannot be locked)
    HRESULT hr = FillSurface(updateLockable, reinterpret_cast<const uint8_t*>(data), _impl->width, _impl->height);
    if (FAILED(hr))
    {
        return false;
    }

    // Transfer from CPU surface to GPU texture surface (the non-displayed one)
    ComPtr<IDirect3DDevice9> device;
    if (!_impl->d3d9Texture || FAILED(_impl->d3d9Texture->GetDevice(&device)) || !device)
    {
        return false;
    }
    hr = device->UpdateSurface(updateLockable, nullptr, updateGPUSurface, nullptr);
    if (FAILED(hr))
    {
        return false;
    }

    // The surfaces swap only once the GPU confirms the upload. Wait a little (usually enough); if it
    // is not done, it stays pending and is confirmed by the next Update or GetNativeTexturePtr.
    _impl->query->Issue(D3DISSUE_END);
    _impl->pending = true;
    return _impl->ResolvePending(Impl::kFastWaitMs) != WaitResult::Failed;
}

bool D3D9ExTexture::IsUploadPending() const
{
    return _impl && _impl->pending;
}

void D3D9ExTexture::SetForcedQueryResultForTesting(long hr, bool enabled)
{
    if (_impl)
    {
        _impl->forcedQueryResult = enabled ? std::optional<HRESULT>(static_cast<HRESULT>(hr)) : std::nullopt;
    }
}

void* D3D9ExTexture::GetNativeTexturePtr()
{
    if (!_impl)
    {
        return nullptr;
    }

    // Swap first if the pending upload finished meanwhile (single poll, never blocks).
    _impl->ResolvePending(0);

    // Return the surface currently being displayed, not the one being updated
    IDirect3DSurface9* displaySurface = _impl->displayingAlt ? _impl->d3d9SurfaceAlt.Get() : _impl->d3d9Surface.Get();

    if (!displaySurface)
    {
        return nullptr;
    }

    // DEBUG: Log texture pointer requests (called frequently by D3DImage)
    static int getCount = 0;
    if (++getCount % 60 == 0)  // Log every 60th call to reduce noise
    {
        GifBolt::DebugLog("[GetNativeTexturePtr] Call #%d, returning %s surface\n",
                 getCount, _impl->displayingAlt ? "Alt" : "Primary");
    }

    // Borrowed, like the D3D11 backend: nobody releases it, and D3DImage.SetBackBuffer takes its own
    // reference. Valid until the next Update/GetNativeTexturePtr swap or the texture is destroyed.
    return displaySurface;
}

void* D3D9ExTexture::GetSharedResourceHandle() const
{
    if (!_impl)
    {
        return nullptr;
    }

    // Return the handle for the surface currently being displayed
    return _impl->displayingAlt ? _impl->sharedHandleAlt : _impl->sharedHandle;
}

void* D3D9ExTexture::GetD3D11TexturePtr() const
{
    // D3D9Ex doesn't support D3D11 interop - return nullptr
    return nullptr;
}

}  // namespace Renderer
}  // namespace GifBolt

#endif  // _WIN32
