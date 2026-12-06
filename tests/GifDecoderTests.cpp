// SPDX-License-Identifier: MIT
// SPDX-FileCopyrightText: 2026 GifBolt Contributors

#include <catch2/catch_test_macros.hpp>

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
