// SPDX-License-Identifier: MIT
// SPDX-FileCopyrightText: 2026 GifBolt Contributors

// Windows only: D3D9Ex uploads, the reused event query and the bounded wait. The device tests skip
// when no D3D9Ex device can be created (the CI runner has a software adapter).

#ifdef _WIN32

#include <catch2/catch_test_macros.hpp>
#include <algorithm>
#include <memory>
#include <vector>

#include <d3d9.h>

#include "D3D9ExDeviceCommandContext.h"
#include "D3D9ExSync.h"
#include "D3D9ExTexture.h"

using namespace GifBolt::Renderer;

namespace
{
/// Query double with a scripted GetData: S_FALSE `falseCount` times, then `final`.
struct FakeQuery
{
    int falseCount;
    HRESULT final;
    int calls = 0;
    HRESULT GetData(void*, DWORD, DWORD)
    {
        return calls++ < falseCount ? S_FALSE : final;
    }
};

struct Fixture
{
    std::unique_ptr<D3D9ExDeviceCommandContext> context;
    std::shared_ptr<D3D9ExTexture> texture;
    std::vector<uint8_t> pixels;

    explicit Fixture(uint8_t fill)
    {
        try
        {
            context = std::make_unique<D3D9ExDeviceCommandContext>();
            pixels.assign(64 * 48 * 4, fill);
            texture = std::dynamic_pointer_cast<D3D9ExTexture>(
                context->CreateTexture(64, 48, pixels.data(), pixels.size()));
        }
        catch (const std::exception&)
        {
            texture.reset();
        }
    }
};

/// The pointer is AddRef'd by GetNativeTexturePtr; the test drops that reference.
void* Displayed(D3D9ExTexture& texture)
{
    auto* surface = static_cast<IUnknown*>(texture.GetNativeTexturePtr());
    if (surface != nullptr)
    {
        surface->Release();
    }
    return surface;
}
}  // namespace

TEST_CASE("Bounded event wait reports done, timeout and failure", "[D3D9Ex]")
{
    FakeQuery done{3, S_OK};
    REQUIRE(WaitForEventQuery(&done, 1000) == WaitResult::Done);
    REQUIRE(done.calls == 4);

    FakeQuery stalled{1 << 30, S_OK};
    const ULONGLONG start = GetTickCount64();
    REQUIRE(WaitForEventQuery(&stalled, 30) == WaitResult::Timeout);
    REQUIRE(GetTickCount64() - start < 1000);

    FakeQuery lost{2, D3DERR_DEVICELOST};
    REQUIRE(WaitForEventQuery(&lost, 1000) == WaitResult::Failed);

    FakeQuery once{1 << 30, S_OK};
    REQUIRE(WaitForEventQuery(&once, 0) == WaitResult::Timeout);
    REQUIRE(once.calls == 1);
}

TEST_CASE("Many create, upload and swap loops reuse the query without leaking or crashing", "[D3D9Ex][Stress]")
{
    Fixture first(0x10);
    if (!first.texture)
    {
        SKIP("No D3D9Ex device here");
    }
    for (int round = 0; round < 50; ++round)
    {
        Fixture f(static_cast<uint8_t>(round));
        REQUIRE(f.texture);
        for (int frame = 0; frame < 200; ++frame)
        {
            std::fill(f.pixels.begin(), f.pixels.end(), static_cast<uint8_t>(frame));
            if (!f.texture->Update(f.pixels.data(), f.pixels.size()))
            {
                continue;  // dropped while the GPU was busy: allowed
            }
            REQUIRE(Displayed(*f.texture) != nullptr);
        }
        // A confirmed upload leaves nothing pending once the GPU is idle.
        f.context->Flush();
        Displayed(*f.texture);
        REQUIRE_FALSE(f.texture->IsUploadPending());
    }
}

TEST_CASE("A confirmed upload swaps the displayed surface", "[D3D9Ex]")
{
    Fixture f(0x20);
    if (!f.texture)
    {
        SKIP("No D3D9Ex device here");
    }
    void* before = Displayed(*f.texture);
    REQUIRE(f.texture->Update(f.pixels.data(), f.pixels.size()));
    f.context->Flush();
    void* after = Displayed(*f.texture);  // polls the pending upload
    REQUIRE_FALSE(f.texture->IsUploadPending());
    REQUIRE(after != before);
}

TEST_CASE("A timed-out wait does not swap, a failed wait does not swap, a later confirmation does", "[D3D9Ex]")
{
    Fixture f(0x30);
    if (!f.texture)
    {
        SKIP("No D3D9Ex device here");
    }
    void* before = Displayed(*f.texture);

    // GPU never reports done: the upload stays pending, the old surface stays displayed, the next
    // frame is dropped rather than written into the unconfirmed surface.
    f.texture->SetForcedQueryResultForTesting(S_FALSE, true);
    REQUIRE(f.texture->Update(f.pixels.data(), f.pixels.size()));
    REQUIRE(f.texture->IsUploadPending());
    REQUIRE(Displayed(*f.texture) == before);
    REQUIRE_FALSE(f.texture->Update(f.pixels.data(), f.pixels.size()));
    REQUIRE(Displayed(*f.texture) == before);

    // The GPU confirms: the pending upload shows now.
    f.texture->SetForcedQueryResultForTesting(S_OK, true);
    void* confirmed = Displayed(*f.texture);
    REQUIRE_FALSE(f.texture->IsUploadPending());
    REQUIRE(confirmed != before);

    // Device lost during the wait: failure reported, nothing swapped.
    f.texture->SetForcedQueryResultForTesting(D3DERR_DEVICELOST, true);
    REQUIRE_FALSE(f.texture->Update(f.pixels.data(), f.pixels.size()));
    REQUIRE_FALSE(f.texture->IsUploadPending());
    REQUIRE(Displayed(*f.texture) == confirmed);

    // Recovered: uploads work again.
    f.texture->SetForcedQueryResultForTesting(S_OK, false);
    REQUIRE(f.texture->Update(f.pixels.data(), f.pixels.size()));
}

TEST_CASE("Flush is a bounded GPU sync", "[D3D9Ex]")
{
    Fixture f(0x40);
    if (!f.texture)
    {
        SKIP("No D3D9Ex device here");
    }
    const ULONGLONG start = GetTickCount64();
    for (int i = 0; i < 20; ++i)
    {
        f.context->Flush();
    }
    REQUIRE(GetTickCount64() - start < 5000);
}

#endif  // _WIN32
