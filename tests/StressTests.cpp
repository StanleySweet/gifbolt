// SPDX-License-Identifier: MIT
// SPDX-FileCopyrightText: 2026 GifBolt Contributors

#include <catch2/catch_test_macros.hpp>
#include <cstdlib>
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
                REQUIRE(decoder.GetFrameCount() > 1);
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
