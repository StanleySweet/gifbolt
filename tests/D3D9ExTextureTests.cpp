// SPDX-License-Identifier: MIT
// SPDX-FileCopyrightText: 2026 GifBolt Contributors

// Windows only: D3D9Ex uploads, the single surface, the reused event query and the bounded wait. The device tests skip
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

/// GetNativeTexturePtr returns a borrowed pointer (no AddRef).
void* Displayed(D3D9ExTexture& texture)
{
    return texture.GetNativeTexturePtr();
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

TEST_CASE("Many create and upload loops reuse the query without leaking or crashing", "[D3D9Ex][Stress]")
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
        void* surface = Displayed(*f.texture);
        for (int frame = 0; frame < 200; ++frame)
        {
            std::fill(f.pixels.begin(), f.pixels.end(), static_cast<uint8_t>(frame));
            f.texture->Update(f.pixels.data(), f.pixels.size());  // dropped while the GPU was busy: allowed
            REQUIRE(Displayed(*f.texture) == surface);
        }
    }
}

TEST_CASE("The surface stays the same across uploads, so D3DImage keeps one back buffer", "[D3D9Ex]")
{
    Fixture f(0x20);
    if (!f.texture)
    {
        SKIP("No D3D9Ex device here");
    }
    void* before = Displayed(*f.texture);
    REQUIRE(before != nullptr);
    REQUIRE(f.texture->Update(f.pixels.data(), f.pixels.size()));
    REQUIRE(Displayed(*f.texture) == before);
}

TEST_CASE("A timed-out or failed wait drops the frame and a later upload works", "[D3D9Ex]")
{
    Fixture f(0x30);
    if (!f.texture)
    {
        SKIP("No D3D9Ex device here");
    }
    void* surface = Displayed(*f.texture);

    // GPU never reports done: the frame is dropped, the surface does not change.
    f.texture->SetForcedQueryResultForTesting(S_FALSE, true);
    REQUIRE_FALSE(f.texture->Update(f.pixels.data(), f.pixels.size()));
    REQUIRE(Displayed(*f.texture) == surface);

    // Device lost during the wait: failure reported.
    f.texture->SetForcedQueryResultForTesting(D3DERR_DEVICELOST, true);
    REQUIRE_FALSE(f.texture->Update(f.pixels.data(), f.pixels.size()));
    REQUIRE(Displayed(*f.texture) == surface);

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
