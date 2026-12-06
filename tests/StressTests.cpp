// SPDX-License-Identifier: MIT
// SPDX-FileCopyrightText: 2026 GifBolt Contributors

#include <catch2/catch_test_macros.hpp>
#include <atomic>
#include <cstdlib>
#include <thread>
#include <vector>

#include "GifDecoder.h"

using namespace GifBolt;

namespace
{
int Iterations()
{
    const char* env = std::getenv("GIFBOLT_STRESS_ITERATIONS");
    return env != nullptr ? std::atoi(env) : 200;
}

std::vector<Renderer::Backend> Backends()
{
    return {Renderer::Backend::DUMMY, Renderer::Backend::D3D11, Renderer::Backend::Metal,
            Renderer::Backend::D3D9Ex};
}
}  // namespace

// The GPU backends throw when they are unavailable on this machine; the point here is that creating
// and destroying a decoder (and the device and textures it owns) never crashes, whatever the backend.
TEST_CASE("Creating and destroying a decoder with every backend is safe", "[Stress]")
{
    for (const auto backend : Backends())
    {
        for (int i = 0; i < Iterations(); ++i)
        {
            try
            {
                GifDecoder decoder(backend);
            }
            catch (const std::exception&)
            {
                break;  // backend unavailable here
            }
        }
    }
}

TEST_CASE("Destroying a decoder with a texture and a running prefetch is safe", "[Stress]")
{
    for (const auto backend : Backends())
    {
        for (int i = 0; i < Iterations(); ++i)
        {
            try
            {
                GifDecoder decoder(backend);
                REQUIRE(decoder.LoadFromFile("assets/sample.gif"));
                decoder.StartPrefetching(0);
                decoder.GetNativeTexturePtr(0);
                decoder.GetFrame(1);
            }
            catch (const std::exception&)
            {
                break;  // backend unavailable here
            }
        }
    }
}

// The loader thread publishes the parsed GIF once; every reader called while it still runs must wait
// for it or read data that is immutable by then. Meant to be run under ThreadSanitizer.
TEST_CASE("Every reader is safe while the background load is still running", "[Stress]")
{
    const char* const assets[] = {"assets/sample.gif", "assets/large.gif"};
    for (const char* asset : assets)
    {
        for (int i = 0; i < Iterations(); ++i)
        {
            GifDecoder decoder(Renderer::Backend::DUMMY);
            REQUIRE(decoder.LoadFromFile(asset));

            std::atomic<uint32_t> frameCount{0};
            std::atomic<int> failures{0};

            // Readers that may share the decoder between threads.
            std::vector<std::thread> readers;
            for (int t = 0; t < 3; ++t)
            {
                readers.emplace_back(
                    [&]
                    {
                        const uint32_t count = decoder.GetFrameCount();
                        frameCount = count;
                        if (count == 0 || decoder.GetWidth() == 0 || decoder.GetHeight() == 0)
                        {
                            ++failures;
                        }
                        (void)decoder.IsLooping();
                        (void)decoder.GetBackgroundColor();
                        (void)decoder.GetMinFrameDelayMs();
                        (void)decoder.GetMaxCachedFrames();
                        (void)decoder.GetBackend();
                        if (decoder.GetFrame(0)->delayMs == 0)
                        {
                            ++failures;
                        }
                        (void)decoder.HasTransparency();
                        decoder.SetCurrentFrame(1);
                    });
            }

            // The pixel and texture readers belong to one consumer thread.
            std::thread consumer(
                [&]
                {
                    if (decoder.GetFramePixelsBGRA32Premultiplied(0) == nullptr)
                    {
                        ++failures;
                    }
                    uint32_t w = 0;
                    uint32_t h = 0;
                    (void)decoder.GetFramePixelsBGRA32PremultipliedScaled(0, 16, 16, w, h);
                    (void)decoder.GetNativeTexturePtr(0);
                    (void)decoder.UpdateGpuTexture(0);
                    (void)decoder.AdvanceFrameAndUpdateGpuTexture();
                    (void)decoder.GetCurrentGpuTexturePtr();
                    decoder.ResetCanvas();
                });

            for (auto& reader : readers)
            {
                reader.join();
            }
            consumer.join();

            REQUIRE(failures == 0);
            REQUIRE(frameCount > 0);
        }
    }
}

TEST_CASE("Readers see nothing, not a torn state, when the load fails", "[Stress]")
{
    for (int i = 0; i < Iterations(); ++i)
    {
        GifDecoder decoder(Renderer::Backend::DUMMY);
        const uint8_t junk[] = {'G', 'I', 'F', '8', '9', 'a', 1, 0, 1, 0, 0, 0, 0, 0x3B};
        decoder.LoadFromMemory(junk, sizeof(junk));
        std::thread reader([&] { (void)decoder.GetFrameCount(); (void)decoder.IsLooping(); });
        REQUIRE(decoder.GetFramePixelsBGRA32Premultiplied(0) == nullptr);
        reader.join();
        REQUIRE(decoder.GetFrameCount() == 0);
    }
}
