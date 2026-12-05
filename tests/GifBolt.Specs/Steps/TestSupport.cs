// SPDX-License-Identifier: MIT
using System;

namespace GifBolt.Specs
{
    internal static class Sample
    {
        public static string Path => System.IO.Path.Combine(AppContext.BaseDirectory, "assets", "sample.gif");
    }
}
