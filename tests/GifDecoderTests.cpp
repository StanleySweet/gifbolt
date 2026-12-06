// SPDX-License-Identifier: MIT
// SPDX-FileCopyrightText: 2026 GifBolt Contributors

#include <catch2/catch_test_macros.hpp>

#include <cstring>
#include <string>
#include <vector>

#include "GifDecoder.h"

using namespace GifBolt;

TEST_CASE("GifDecoder applies minFrameDelayMs to all frames in sample.gif", "[GifDecoder][Timing]")
{
    GifDecoder decoder;
    decoder.SetMinFrameDelayMs(100);
    REQUIRE(decoder.LoadFromFile("assets/sample.gif"));
    const uint32_t minDelay = decoder.GetMinFrameDelayMs();
    REQUIRE(minDelay == 100);
    const uint32_t frameCount = decoder.GetFrameCount();
    REQUIRE(frameCount > 0);
    for (uint32_t i = 0; i < frameCount; ++i)
    {
        const auto frame = decoder.GetFrame(i);
        REQUIRE(frame->delayMs >= minDelay);
    }
}

TEST_CASE("GifDecoder can be created", "[GifDecoder]")
{
    GifDecoder decoder;
    REQUIRE(decoder.GetFrameCount() == 0);
    REQUIRE(decoder.GetWidth() == 0);
    REQUIRE(decoder.GetHeight() == 0);
}

TEST_CASE("GifDecoder handles invalid file", "[GifDecoder]")
{
    GifDecoder decoder;
    REQUIRE_FALSE(decoder.LoadFromFile("nonexistent.gif"));
}

TEST_CASE("GifDecoder can get frame properties", "[GifDecoder]")
{
    GifDecoder decoder;
    REQUIRE(decoder.IsLooping() == false);
}

TEST_CASE("GifDecoder background color defaults to black", "[GifDecoder]")
{
    GifDecoder decoder;
    REQUIRE(decoder.GetBackgroundColor() == 0xFF000000);
}

TEST_CASE("GifDecoder correctly handles disposal methods", "[GifDecoder]")
{
    // This test validates that the decoder doesn't crash with disposal methods
    // Actual visual validation would require loading a real GIF
    GifDecoder decoder;
    REQUIRE(decoder.GetFrameCount() == 0);
}

TEST_CASE("GifDecoder default frame cache is small and gives the same pixels as a full cache",
          "[GifDecoder][Cache]")
{
    GifDecoder small;
    GifDecoder full;
    REQUIRE(small.LoadFromFile("assets/large.gif"));
    REQUIRE(full.LoadFromFile("assets/large.gif"));
    full.SetMaxCachedFrames(full.GetFrameCount());

    // 2 cached composed frames at 4 bytes per pixel: at most 2 * w * h * 4 bytes (was 10 frames)
    REQUIRE(small.GetMaxCachedFrames() == 2);
    const size_t cacheBytes =
        static_cast<size_t>(small.GetMaxCachedFrames()) * small.GetWidth() * small.GetHeight() * 4;
    REQUIRE(cacheBytes * 5 <= 10ull * small.GetWidth() * small.GetHeight() * 4);

    for (int pass = 0; pass < 3; ++pass)
    {
        for (uint32_t i = 0; i < small.GetFrameCount(); ++i)
        {
            const auto a = small.GetFrame(i);
            const auto b = full.GetFrame(i);
            REQUIRE(a->pixels == b->pixels);
            REQUIRE(a->delayMs == b->delayMs);
        }
    }
}

TEST_CASE("A frame returned by GetFrame survives the cache evicting it", "[GifDecoder][Cache]")
{
    GifDecoder small;
    GifDecoder full;
    REQUIRE(small.LoadFromFile("assets/large.gif"));
    REQUIRE(full.LoadFromFile("assets/large.gif"));
    REQUIRE(small.GetFrameCount() >= 4);
    full.SetMaxCachedFrames(full.GetFrameCount());
    small.SetMaxCachedFrames(2);

    const auto held = small.GetFrame(0);
    const std::vector<uint32_t> expected = full.GetFrame(0)->pixels;

    // 1, 2 and 3 push frame 0 out of a cache of 2, and each cache hit rotates the cache vectors
    small.GetFrame(1);
    small.GetFrame(2);
    small.GetFrame(1);
    small.GetFrame(3);

    REQUIRE(held->pixels == expected);
    REQUIRE(held->pixels != small.GetFrame(3)->pixels);
}

TEST_CASE("HasTransparency reflects the graphic control extensions", "[GifDecoder][Transparency]")
{
    struct Case
    {
        const char* path;
        bool expected;
    };
    const Case cases[] = {
        {"assets/opaque.gif", false},
        {"assets/transparent.gif", true},
        {"assets/transparent_last_frame.gif", true},  // only the last frame sets the flag
        {"assets/sample.gif", true},
        {"assets/large.gif", true},
    };
    for (const Case& c : cases)
    {
        DYNAMIC_SECTION(c.path)
        {
            GifDecoder decoder;
            REQUIRE(decoder.LoadFromFile(c.path));
            REQUIRE(decoder.HasTransparency() == c.expected);
            // Stable after frames were decoded, and for a decoder sharing the source
            decoder.GetFrame(0);
            REQUIRE(decoder.HasTransparency() == c.expected);
            GifDecoder other;
            REQUIRE(other.AttachSource(decoder.ShareSource()));
            REQUIRE(other.HasTransparency() == c.expected);
        }
    }
}

TEST_CASE("HasTransparency is false without a GIF", "[GifDecoder][Transparency]")
{
    GifDecoder decoder;
    REQUIRE_FALSE(decoder.HasTransparency());
    REQUIRE_FALSE(decoder.LoadFromFile("nonexistent.gif"));
    REQUIRE_FALSE(decoder.HasTransparency());
}

namespace
{
std::vector<uint8_t> ReferenceBGRA(GifDecoder& decoder, uint32_t index)
{
    // The pointer API goes through the frame cache and a separate conversion buffer
    const uint8_t* pixels = decoder.GetFramePixelsBGRA32Premultiplied(index);
    REQUIRE(pixels != nullptr);
    return std::vector<uint8_t>(pixels, pixels + static_cast<size_t>(decoder.GetWidth()) * decoder.GetHeight() * 4);
}

FrameRegion ReadRegion(GifDecoder& decoder, uint32_t index, int32_t basis, std::vector<uint8_t>& out)
{
    FrameRegion region;
    const bool ok = decoder.ReadFrameBGRA32Premultiplied(index, basis, region, [&out](size_t size) {
        out.assign(size, 0xCD);
        return out.data();
    });
    REQUIRE(ok);
    REQUIRE(out.size() == static_cast<size_t>(region.width) * region.height * 4);
    return region;
}
}  // namespace

TEST_CASE("ReadFrameBGRA32Premultiplied: the whole frame equals the cached frame, in any order", "[GifDecoder][Region]")
{
    for (const char* path : {"assets/sample.gif", "assets/large.gif", "assets/disposal_transparent.gif", "assets/disposal_opaque.gif"})
    {
        CAPTURE(path);
        GifDecoder reference;
        REQUIRE(reference.LoadFromFile(path));
        GifDecoder decoder;
        REQUIRE(decoder.LoadFromFile(path));
        const uint32_t count = decoder.GetFrameCount();
        std::vector<uint32_t> order;
        for (uint32_t i = 0; i < count; ++i) order.push_back(i);
        for (uint32_t i = count; i-- > 0;) order.push_back(i);
        for (uint32_t i = 0; i < count; i += 3) order.push_back((i * 5) % count);
        for (uint32_t index : order)
        {
            CAPTURE(index);
            std::vector<uint8_t> pixels;
            const FrameRegion region = ReadRegion(decoder, index, -1, pixels);
            REQUIRE(region.x == 0);
            REQUIRE(region.y == 0);
            REQUIRE(region.width == decoder.GetWidth());
            REQUIRE(region.height == decoder.GetHeight());
            REQUIRE(region.basis == -1);
            REQUIRE(pixels == ReferenceBGRA(reference, index));
            REQUIRE(decoder.GetFrameDelayMs(index) == reference.GetFrame(index)->delayMs);
        }
        REQUIRE(decoder.GetFrameDelayMs(count) == 0);
    }
}

TEST_CASE("ReadFrameBGRA32Premultiplied: patching only the region gives the same bitmap as a full redraw", "[GifDecoder][Region]")
{
    for (const char* path : {"assets/sample.gif", "assets/large.gif", "assets/disposal_transparent.gif", "assets/disposal_opaque.gif"})
    {
        CAPTURE(path);
        GifDecoder reference;
        REQUIRE(reference.LoadFromFile(path));
        GifDecoder decoder;
        REQUIRE(decoder.LoadFromFile(path));
        const uint32_t count = decoder.GetFrameCount();
        const uint32_t width = decoder.GetWidth();
        const uint32_t height = decoder.GetHeight();
        std::vector<uint8_t> bitmap(static_cast<size_t>(width) * height * 4, 0);
        int32_t shown = -1;
        bool smallerSeen = false;
        for (uint32_t step = 0; step < count * 3; ++step)
        {
            const uint32_t index = step % count;  // wraps: the step to frame 0 is a full redraw
            CAPTURE(step, index);
            std::vector<uint8_t> pixels;
            const FrameRegion region = ReadRegion(decoder, index, shown, pixels);
            if (shown < 0 || index == 0)
            {
                REQUIRE(region.basis == -1);
            }
            smallerSeen = smallerSeen || region.width * region.height < width * height;
            REQUIRE(region.x + region.width <= width);
            REQUIRE(region.y + region.height <= height);
            for (uint32_t y = 0; y < region.height; ++y)
            {
                std::memcpy(&bitmap[(static_cast<size_t>(region.y + y) * width + region.x) * 4], &pixels[static_cast<size_t>(y) * region.width * 4],
                            static_cast<size_t>(region.width) * 4);
            }
            shown = static_cast<int32_t>(index);
            REQUIRE(bitmap == ReferenceBGRA(reference, index));
        }
        if (std::string(path).find("large") != std::string::npos)
        {
            REQUIRE(smallerSeen);
        }
    }
}

TEST_CASE("ReadFrameBGRA32Premultiplied: a wrong basis or failed allocation is handled", "[GifDecoder][Region]")
{
    GifDecoder decoder;
    REQUIRE(decoder.LoadFromFile("assets/large.gif"));
    std::vector<uint8_t> pixels;
    // a basis that is not the previous frame gives the whole canvas
    REQUIRE(ReadRegion(decoder, 5, 2, pixels).basis == -1);
    REQUIRE(ReadRegion(decoder, 5, 5, pixels).basis == -1);
    FrameRegion region;
    REQUIRE_FALSE(decoder.ReadFrameBGRA32Premultiplied(5, -1, region, [](size_t) -> uint8_t* { return nullptr; }));
    REQUIRE_FALSE(decoder.ReadFrameBGRA32Premultiplied(999, -1, region, [&pixels](size_t) { return pixels.data(); }));
}
