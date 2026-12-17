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
    ComPtr<IDirect3DTexture9> d3d9Texture;        // The one GPU texture, D3DImage's back buffer for good
    ComPtr<IDirect3DSurface9> d3d9Surface;        // Its surface
    ComPtr<IDirect3DSurface9> lockableSurface;    // CPU-lockable staging surface
    HANDLE sharedHandle;
    ComPtr<IDirect3DQuery9> query;  // One event query, reused by every upload
    std::optional<HRESULT> forcedQueryResult;  // Tests only: replaces what GetData reports

    static constexpr DWORD kInitialWaitMs = 100;  // Bound for the upload done in the constructor
    static constexpr DWORD kUpdateWaitMs = 10;    // How long Update waits for its upload (caller holds the D3DImage lock)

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

    Impl(void* d3d9Device, uint32_t w, uint32_t h, const void* initialData, size_t initialDataSize)
        : width(w), height(h), sharedHandle(nullptr)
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

        // Create separate lockable offscreen surface for CPU pixel upload
        hr = device->CreateOffscreenPlainSurface(width, height, D3DFMT_A8R8G8B8,
                                                  D3DPOOL_SYSTEMMEM, &lockableSurface, nullptr);
        if (FAILED(hr))
        {
            throw std::runtime_error("Failed to create lockable surface");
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

            const uint8_t* src = reinterpret_cast<const uint8_t*>(initialData);
            hr = UploadToSurface(device, lockableSurface.Get(), d3d9Surface.Get(), src, width, height);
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

    // data is already BGRA premultiplied from GetFramePixelsBGRA32Premultiplied
    const size_t bufferSize = static_cast<size_t>(_impl->width) * _impl->height * 4;
    if (dataSize < bufferSize)
    {
        return false;
    }

    // Lock the staging surface (render target surfaces cannot be locked)
    HRESULT hr = FillSurface(_impl->lockableSurface.Get(), reinterpret_cast<const uint8_t*>(data), _impl->width,
                             _impl->height);
    if (FAILED(hr))
    {
        return false;
    }

    // Transfer from CPU surface to the GPU surface, which stays the same for the whole life of the texture.
    ComPtr<IDirect3DDevice9> device;
    if (!_impl->d3d9Texture || FAILED(_impl->d3d9Texture->GetDevice(&device)) || !device)
    {
        return false;
    }
    hr = device->UpdateSurface(_impl->lockableSurface.Get(), nullptr, _impl->d3d9Surface.Get(), nullptr);
    if (FAILED(hr))
    {
        return false;
    }

    // The caller holds the D3DImage lock, so WPF is not reading the surface: wait (bounded) for the GPU, so the
    // dirty rect it adds next covers finished pixels. On a timeout the frame is dropped; the next Update rewrites it.
    _impl->query->Issue(D3DISSUE_END);
    return _impl->WaitQuery(Impl::kUpdateWaitMs) == WaitResult::Done;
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
    // Borrowed, like the D3D11 backend: nobody releases it, and D3DImage.SetBackBuffer takes its own
    // reference. Valid until the texture is destroyed.
    return _impl ? _impl->d3d9Surface.Get() : nullptr;
}

void* D3D9ExTexture::GetSharedResourceHandle() const
{
    return _impl ? _impl->sharedHandle : nullptr;
}

void* D3D9ExTexture::GetD3D11TexturePtr() const
{
    // D3D9Ex doesn't support D3D11 interop - return nullptr
    return nullptr;
}

}  // namespace Renderer
}  // namespace GifBolt

#endif  // _WIN32
