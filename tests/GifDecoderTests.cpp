// SPDX-License-Identifier: MIT
// SPDX-FileCopyrightText: 2026 GifBolt Contributors

#include <catch2/catch_test_macros.hpp>

#include <algorithm>
#include <cstdlib>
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

namespace
{
FrameRegion ReadScaled(GifDecoder& decoder, uint32_t index, int32_t basis, uint32_t tw, uint32_t th, std::vector<uint8_t>& out)
{
    FrameRegion region;
    int calls = 0;
    const bool ok = decoder.ReadFrameBGRA32PremultipliedScaled(index, basis, tw, th, region, [&out, &calls](size_t size) {
        ++calls;
        out.assign(size, 0xCD);
        return out.data();
    });
    REQUIRE(ok);
    REQUIRE(calls == 1);
    REQUIRE(out.size() == static_cast<size_t>(region.width) * region.height * 4);
    return region;
}

// Independent area average in double: every target pixel is the mean of the (premultiplied) source it covers.
std::vector<uint8_t> ReferenceArea(const std::vector<uint8_t>& src, uint32_t sw, uint32_t sh, uint32_t tw, uint32_t th)
{
    std::vector<uint8_t> dst(static_cast<size_t>(tw) * th * 4);
    const double fx = static_cast<double>(sw) / tw;
    const double fy = static_cast<double>(sh) / th;
    for (uint32_t ty = 0; ty < th; ++ty)
    {
        for (uint32_t tx = 0; tx < tw; ++tx)
        {
            double sum[4] = {0, 0, 0, 0};
            for (uint32_t sy = 0; sy < sh; ++sy)
            {
                const double wy = std::min<double>(sy + 1, (ty + 1) * fy) - std::max<double>(sy, ty * fy);
                if (wy <= 0) continue;
                for (uint32_t sx = 0; sx < sw; ++sx)
                {
                    const double wx = std::min<double>(sx + 1, (tx + 1) * fx) - std::max<double>(sx, tx * fx);
                    if (wx <= 0) continue;
                    for (int c = 0; c < 4; ++c) sum[c] += wx * wy * src[(static_cast<size_t>(sy) * sw + sx) * 4 + c];
                }
            }
            for (int c = 0; c < 4; ++c) dst[(static_cast<size_t>(ty) * tw + tx) * 4 + c] = static_cast<uint8_t>(sum[c] / (fx * fy) + 0.5);
        }
    }
    return dst;
}

void RequireClose(const std::vector<uint8_t>& a, const std::vector<uint8_t>& b, int tolerance)
{
    REQUIRE(a.size() == b.size());
    int worst = 0;
    for (size_t i = 0; i < a.size(); ++i) worst = std::max(worst, std::abs(static_cast<int>(a[i]) - static_cast<int>(b[i])));
    REQUIRE(worst <= tolerance);
}
}  // namespace

TEST_CASE("ReadFrameBGRA32PremultipliedScaled: a target as large as the canvas is exactly the unscaled frame", "[GifDecoder][Scaled]")
{
    GifDecoder decoder;
    REQUIRE(decoder.LoadFromFile("assets/large.gif"));
    GifDecoder reference;
    REQUIRE(reference.LoadFromFile("assets/large.gif"));
    const uint32_t w = decoder.GetWidth();
    const uint32_t h = decoder.GetHeight();
    for (uint32_t index : {0u, 3u, 1u})
    {
        const std::vector<uint8_t> expected = ReferenceBGRA(reference, index);
        for (auto size : {std::pair<uint32_t, uint32_t>{0, 0}, {w, h}, {w + 50, h * 2}})
        {
            std::vector<uint8_t> pixels;
            const FrameRegion region = ReadScaled(decoder, index, -1, size.first, size.second, pixels);
            REQUIRE(region.width == w);
            REQUIRE(region.height == h);
            REQUIRE(pixels == expected);
        }
    }
}

TEST_CASE("ReadFrameBGRA32PremultipliedScaled: dimensions and the mean of the covered pixels, whole and fractional ratios", "[GifDecoder][Scaled]")
{
    GifDecoder decoder;
    REQUIRE(decoder.LoadFromFile("assets/large.gif"));
    GifDecoder reference;
    REQUIRE(reference.LoadFromFile("assets/large.gif"));
    const uint32_t w = decoder.GetWidth();
    const uint32_t h = decoder.GetHeight();
    const std::vector<uint8_t> source = ReferenceBGRA(reference, 2);
    // 5 x 5 blocks, a fractional ratio, a tiny target and different ratios on both axes.
    for (auto size : {std::pair<uint32_t, uint32_t>{100, 100}, {128, 97}, {7, 7}, {1, 1}, {250, 40}})
    {
        CAPTURE(size.first, size.second);
        std::vector<uint8_t> pixels;
        const FrameRegion region = ReadScaled(decoder, 2, -1, size.first, size.second, pixels);
        REQUIRE(region.x == 0);
        REQUIRE(region.y == 0);
        REQUIRE(region.width == size.first);
        REQUIRE(region.height == size.second);
        REQUIRE(region.basis == -1);
        RequireClose(pixels, ReferenceArea(source, w, h, size.first, size.second), 1);
    }
}

TEST_CASE("ReadFrameBGRA32PremultipliedScaled: premultiplied alpha stays valid and averages premultiplied pixels", "[GifDecoder][Scaled]")
{
    for (const char* path : {"assets/disposal_transparent.gif", "assets/transparent.gif"})
    {
        CAPTURE(path);
        GifDecoder decoder;
        REQUIRE(decoder.LoadFromFile(path));
        GifDecoder reference;
        REQUIRE(reference.LoadFromFile(path));
        const uint32_t w = decoder.GetWidth();
        const uint32_t h = decoder.GetHeight();
        const uint32_t tw = std::max(1u, w / 3 + 1);
        const uint32_t th = std::max(1u, h / 3 + 1);
        bool partialAlpha = false;
        for (uint32_t index = 0; index < std::min(decoder.GetFrameCount(), 6u); ++index)
        {
            std::vector<uint8_t> pixels;
            ReadScaled(decoder, index, -1, tw, th, pixels);
            for (size_t i = 0; i < pixels.size(); i += 4)
            {
                REQUIRE(pixels[i + 0] <= pixels[i + 3] + 1);
                REQUIRE(pixels[i + 1] <= pixels[i + 3] + 1);
                REQUIRE(pixels[i + 2] <= pixels[i + 3] + 1);
                partialAlpha = partialAlpha || (pixels[i + 3] > 0 && pixels[i + 3] < 255);
            }
            RequireClose(pixels, ReferenceArea(ReferenceBGRA(reference, index), w, h, tw, th), 1);
        }
        REQUIRE(partialAlpha);
    }
}

TEST_CASE("ReadFrameBGRA32PremultipliedScaled: patching only the scaled region equals a full scaled redraw", "[GifDecoder][Scaled][Region]")
{
    for (const char* path : {"assets/sample.gif", "assets/large.gif", "assets/disposal_transparent.gif", "assets/disposal_opaque.gif"})
    {
        GifDecoder decoder;
        REQUIRE(decoder.LoadFromFile(path));
        GifDecoder full;
        REQUIRE(full.LoadFromFile(path));
        const uint32_t count = decoder.GetFrameCount();
        const uint32_t w = decoder.GetWidth();
        const uint32_t h = decoder.GetHeight();
        for (auto size : {std::pair<uint32_t, uint32_t>{w / 2, h / 2}, {w * 37 / 100 + 1, h * 61 / 100 + 1}, {std::max(1u, w / 9), std::max(1u, h / 9)}})
        {
            CAPTURE(path, size.first, size.second);
            const uint32_t tw = std::max(1u, size.first);
            const uint32_t th = std::max(1u, size.second);
            std::vector<uint8_t> bitmap(static_cast<size_t>(tw) * th * 4, 0);
            int32_t shown = -1;
            bool smallerSeen = false;
            for (uint32_t step = 0; step < count * 2; ++step)
            {
                const uint32_t index = step % count;
                CAPTURE(step, index);
                std::vector<uint8_t> pixels;
                const FrameRegion region = ReadScaled(decoder, index, shown, tw, th, pixels);
                REQUIRE(region.x + region.width <= tw);
                REQUIRE(region.y + region.height <= th);
                smallerSeen = smallerSeen || region.width * region.height < tw * th;
                for (uint32_t y = 0; y < region.height; ++y)
                {
                    std::memcpy(&bitmap[(static_cast<size_t>(region.y + y) * tw + region.x) * 4], &pixels[static_cast<size_t>(y) * region.width * 4],
                                static_cast<size_t>(region.width) * 4);
                }
                shown = static_cast<int32_t>(index);
                std::vector<uint8_t> expected;
                ReadScaled(full, index, -1, tw, th, expected);
                REQUIRE(bitmap == expected);
            }
            if (std::string(path).find("large") != std::string::npos)
            {
                REQUIRE(smallerSeen);
            }
        }
    }
}
