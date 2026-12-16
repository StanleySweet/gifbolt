// SPDX-License-Identifier: MIT
// SPDX-FileCopyrightText: 2026 GifBolt Contributors

#pragma once

#include <cstdint>
#include <functional>
#include <memory>
#include <string>
#include <vector>

#include "IDeviceCommandContext.h"
#include "ScalingFilter.h"

struct GifFileType;  // giflib

namespace GifBolt
{

/// \enum DisposalMethod
/// \brief Specifies how to dispose of a frame before rendering the next one.
enum class DisposalMethod : uint8_t
{
    None = 0,               ///< No disposal specified (leave pixels as-is)
    DoNotDispose = 1,       ///< Leave frame pixels in place
    RestoreBackground = 2,  ///< Clear frame area to background color
    RestorePrevious = 3     ///< Restore to previous frame state
};

/// \struct GifFrame
/// \brief Represents a single frame in a GIF image.
/// Contains pixel data and timing information for rendering.
struct GifFrame
{
    std::vector<uint32_t> pixels;  ///< RGBA pixel data (32 bits per pixel)
    uint32_t width;                ///< Frame width in pixels
    uint32_t height;               ///< Frame height in pixels
    uint32_t offsetX;              ///< Frame horizontal offset within canvas
    uint32_t offsetY;              ///< Frame vertical offset within canvas
    uint32_t delayMs;              ///< Display duration in milliseconds
    DisposalMethod disposal;       ///< Frame disposal method
    int32_t transparentIndex;      ///< Index of transparent color (-1 if none)
};

/// \struct GifSourceFrame
/// \brief Where one frame sits in the compressed GIF and how it composes; its raster is decoded on demand.
struct GifSourceFrame
{
    uint32_t offsetX = 0;
    uint32_t offsetY = 0;
    uint32_t width = 0;
    uint32_t height = 0;
    int32_t delayCentiseconds = -1;  ///< -1 when the frame has no Graphics Control Extension
    DisposalMethod disposal = DisposalMethod::None;
    int32_t transparentIndex = -1;
    bool interlaced = false;
    size_t descriptorOffset = 0;      ///< Byte offset just after the 0x2C image separator
    std::vector<uint32_t> palette;    ///< Local palette (256 entries, 0xAABBGGRR), empty to use the global one
};

/// \struct GifSource
/// \brief A parsed GIF (immutable once built). Decoders created from the same GIF share one, so the
/// compressed data exists once; each decoder keeps its own canvas, frame cache and raster buffer.
/// Rasters are not kept: a 269-frame 897x505 GIF held 76 MB of them in a 32-bit kiosk.
struct GifSource
{
    std::vector<uint8_t> bytes;           ///< The whole compressed GIF file
    std::vector<GifSourceFrame> frames;   ///< One entry per image, in file order
    std::vector<uint32_t> globalPalette;  ///< 256 entries (0xAABBGGRR); opaque black where the map is shorter
    uint32_t frameCount = 0;         ///< Total number of frames
    uint32_t width = 0;              ///< Canvas width
    uint32_t height = 0;             ///< Canvas height
    uint32_t backgroundColor = 0;    ///< Background color (ABGR)
    bool looping = false;            ///< Whether the GIF carries a looping extension
    bool hasTransparency = false;    ///< Whether any frame sets a transparent color index
    GifSource() = default;
    GifSource(const GifSource&) = delete;
    GifSource& operator=(const GifSource&) = delete;
    ~GifSource() = default;
};

/// \struct FrameRegion
/// \brief The rectangle of the canvas a ReadFrameBGRA32Premultiplied call produced pixels for.
struct FrameRegion
{
    uint32_t x = 0;       ///< Left edge in canvas pixels
    uint32_t y = 0;       ///< Top edge in canvas pixels
    uint32_t width = 0;   ///< Width in pixels
    uint32_t height = 0;  ///< Height in pixels
    int32_t basis = -1;   ///< Frame the region is relative to; -1 when it is the whole canvas
};

/// \class GifDecoder
/// \brief Decodes GIF images from files or URLs.
///
/// Provides functionality to load and decode GIF images, with support for
/// frame iteration, looping detection, and pixel data access.
class GifDecoder
{
   public:
    /// \brief Définit le délai minimal appliqué à chaque frame GIF (en ms).
    /// \param minDelayMs Délai minimal en millisecondes.
    void SetMinFrameDelayMs(uint32_t minDelayMs);

    /// \brief Obtient le délai minimal appliqué à chaque frame GIF (en ms).
    /// \return Délai minimal en millisecondes.
    uint32_t GetMinFrameDelayMs() const;

    /// \brief Sets the maximum number of frames to cache in memory.
    /// \param maxFrames Maximum number of frames to keep in the LRU cache.
    ///                  Must be greater than 0.
    void SetMaxCachedFrames(uint32_t maxFrames);

    /// \brief Gets the maximum number of frames cached in memory.
    /// \return The maximum number of cached frames.
    uint32_t GetMaxCachedFrames() const;

    /// \brief Initializes a new instance of the GifDecoder class.
    GifDecoder();

    /// \brief Initializes a new instance with a specified backend.
    /// \param backend The rendering backend to use (D3D9Ex, D3D11, Metal, Dummy).
    /// \throws std::runtime_error if the specified backend is not available on this platform.
    explicit GifDecoder(Renderer::Backend backend);

    /// \brief Destroys the GifDecoder and releases associated resources.
    ~GifDecoder();

    /// \brief GifDecoder is non-copyable (move-only semantics).
    GifDecoder(const GifDecoder&) = delete;
    /// \brief GifDecoder is non-copyable (move-only semantics).
    GifDecoder& operator=(const GifDecoder&) = delete;

    /// \brief Support move construction.
    GifDecoder(GifDecoder&&) = default;
    /// \brief Support move assignment.
    GifDecoder& operator=(GifDecoder&&) = default;

    /// \brief Loads a GIF image from a file path.
    /// \param filePath The file system path to the GIF image.
    /// \return true if the GIF was loaded successfully; false otherwise.
    bool LoadFromFile(const std::string& filePath);

    /// \brief Loads a GIF image from an in-memory buffer.
    /// \param data Pointer to the GIF data buffer.
    /// \param length Length of the buffer in bytes.
    /// \return true if the GIF was loaded successfully; false otherwise.
    bool LoadFromMemory(const uint8_t* data, size_t length);

    /// \brief Waits until the GIF is parsed and returns the parsed GIF so another decoder can share
    /// it.
    /// \return The parsed GIF, or null when nothing loaded.
    std::shared_ptr<GifSource> ShareSource();

    /// \brief Uses a parsed GIF obtained from another decoder instead of loading one.
    /// \param source The parsed GIF.
    /// \return true when attached.
    bool AttachSource(std::shared_ptr<GifSource> source);

    /// \brief Loads a GIF image from a URL.
    /// \param url The URL to the GIF image.
    /// \return true if the GIF was loaded successfully; false otherwise.
    bool LoadFromUrl(const std::string& url);

    /// \brief Gets the total number of frames in the GIF.
    /// \return The number of frames, or 0 if no GIF is loaded.
    uint32_t GetFrameCount() const;

    /// \brief Gets the frame data at the specified index.
    /// \param index The zero-based index of the frame.
    /// \return The frame. It stays valid after the cache evicts it, so it is safe to hold across
    /// further calls.
    /// \throws std::out_of_range if index >= GetFrameCount().
    std::shared_ptr<const GifFrame> GetFrame(uint32_t index) const;

    /// \brief Gets the width of the GIF image.
    /// \return The width in pixels, or 0 if no GIF is loaded.
    uint32_t GetWidth() const;

    /// \brief Gets the height of the GIF image.
    /// \return The height in pixels, or 0 if no GIF is loaded.
    uint32_t GetHeight() const;

    /// \brief Determines whether the GIF loops indefinitely.
    /// \return true if the GIF should loop; false otherwise.
    bool IsLooping() const;

    /// \brief Gets the background color of the GIF.
    /// \return The background color as RGBA32 (0xAABBGGRR).
    uint32_t GetBackgroundColor() const;

    /// \brief Checks if any frame in the GIF contains transparent pixels.
    /// \return true if the GIF contains transparent pixels (alpha < 255); false otherwise.
    /// \remarks For GIFs with transparency, CPU rendering should be used instead of GPU
    ///         (D3DImage) as GPU paths have limited alpha compositing support in WPF.
    bool HasTransparency() const;

    /// \brief Gets BGRA pixel data with premultiplied alpha for the specified frame.
    /// \param index The zero-based index of the frame.
    /// \return A pointer to BGRA32 premultiplied pixel data, or nullptr on error.
    ///         The data is cached internally and valid until the next call to this function.
    const uint8_t* GetFramePixelsBGRA32Premultiplied(uint32_t index);

    /// \brief Gets the display duration of a frame without composing it.
    /// \param index The zero-based index of the frame.
    /// \return The delay in milliseconds (at least the minimum frame delay), 0 when index is out of
    /// range.
    uint32_t GetFrameDelayMs(uint32_t index) const;

    /// \brief Writes the pixels of a frame as BGRA32 premultiplied straight into a caller buffer.
    /// \param index The zero-based index of the frame.
    /// \param basis The frame the caller's bitmap shows now, or -1 when unknown. Only when
    ///        basis == index - 1 can the region shrink to what changed between the two frames; the
    ///        rest of the bitmap is then already right.
    /// \param region Receives the canvas rectangle written (the whole canvas unless the above
    /// holds).
    /// \param allocate Called once with the byte count (width * height * 4, tightly packed rows);
    ///        returns the buffer to fill, or nullptr to give up.
    /// \return true when the buffer was filled.
    /// \remarks Nothing is added to the frame cache, so no full-frame copy is made.
    bool ReadFrameBGRA32Premultiplied(uint32_t index, int32_t basis, FrameRegion& region,
                                      const std::function<uint8_t*(size_t)>& allocate);

    /// \brief Like ReadFrameBGRA32Premultiplied, but the pixels are the frame scaled down to a
    /// smaller canvas of targetWidth x targetHeight with an exact area average (every target pixel
    /// is the mean of the source pixels it covers, computed on premultiplied alpha).
    /// \param index The zero-based index of the frame.
    /// \param basis As in ReadFrameBGRA32Premultiplied; compared in source frames.
    /// \param targetWidth The scaled canvas width; clamped to 1 .. canvas width.
    /// \param targetHeight The scaled canvas height; clamped to 1 .. canvas height.
    /// \param region Receives the rectangle written, in scaled canvas pixels. A changed source
    /// rectangle is mapped outwards (floor for the left/top, ceil for the right/bottom), so every
    /// scaled pixel that differs from the basis frame is inside it.
    /// \param allocate Called once with the byte count (width * height * 4, tightly packed rows).
    /// \return true when the buffer was filled.
    /// \remarks When the target is not smaller than the canvas the result is exactly the one of
    /// ReadFrameBGRA32Premultiplied. Uses per-thread scratch rows, no allocation per call.
    bool ReadFrameBGRA32PremultipliedScaled(uint32_t index, int32_t basis, uint32_t targetWidth,
                                            uint32_t targetHeight, FrameRegion& region,
                                            const std::function<uint8_t*(size_t)>& allocate);

    /// \brief Gets BGRA pixel data with premultiplied alpha for the specified frame, scaled to
    /// target dimensions.
    /// \param index The zero-based index of the frame.
    /// \param targetWidth The desired output width in pixels.
    /// \param targetHeight The desired output height in pixels.
    /// \param outWidth Output parameter receiving the actual output width.
    /// \param outHeight Output parameter receiving the actual output height.
    /// \param filter The scaling filter to use (Nearest, Bilinear, Bicubic, Lanczos).
    /// \return A pointer to BGRA32 premultiplied scaled pixel data, or nullptr on error.
    ///         The data is cached internally and valid until the next call to this function.
    const uint8_t* GetFramePixelsBGRA32PremultipliedScaled(
        uint32_t index, uint32_t targetWidth, uint32_t targetHeight, uint32_t& outWidth,
        uint32_t& outHeight, ScalingFilter filter = ScalingFilter::Bilinear);

    /// \brief Starts background prefetching of frames ahead of the current playback position.
    /// \param startFrame The frame to start prefetching from.
    /// \remarks This starts a background thread that decodes frames ahead of playback,
    ///          reducing latency for sequential frame access.
    void StartPrefetching(uint32_t startFrame);

    /// \brief Stops background prefetching and joins the prefetch thread.
    void StopPrefetching();

    /// \brief Updates the current playback position for prefetch lookahead.
    /// \param currentFrame The current frame being displayed.
    /// \remarks The prefetch thread uses this to determine which frames to decode next.
    void SetCurrentFrame(uint32_t currentFrame);

    /// \brief Resets the canvas composition state for looping.
    /// \remarks Call this when looping back to frame 0 to ensure proper frame composition.
    ///          This clears the canvas and resets disposal state without reloading the GIF.
    void ResetCanvas();

    /// \brief Gets the rendering backend type.
    /// \return Backend enum value (DUMMY, D3D11, or Metal).
    Renderer::Backend GetBackend() const;

    /// \brief Gets the native GPU texture pointer for zero-copy rendering.
    /// \param frameIndex The frame index to get the texture for.
    /// \return Native texture pointer (ID3D11Texture2D* or MTLTexture*), or nullptr on error.
    void* GetNativeTexturePtr(int frameIndex);

    /// \brief Updates the GPU texture with the specified frame's pixel data.
    /// \param frameIndex The frame index to update to.
    /// \return true if update succeeded; false if no GPU texture or error occurred.
    bool UpdateGpuTexture(int frameIndex);

    /// \brief Advances to the next frame and updates GPU texture (with automatic looping).
    /// \remarks Internally manages frame index with wrapping. Call this repeatedly to animate.
    /// \return true if frame advanced and GPU texture updated; false on error.
    bool AdvanceFrameAndUpdateGpuTexture();

    /// \brief Gets the native GPU texture pointer for the current frame.
    /// \remarks Call AdvanceFrameAndUpdateGpuTexture() first to ensure texture is current.
    /// \return Native texture pointer (ID3D11Texture2D* or MTLTexture*), or nullptr on error.
    void* GetCurrentGpuTexturePtr() const;

    /// \brief Uploads BGRA premultiplied canvas pixels, decoded elsewhere, to the one texture this
    /// decoder keeps for streaming (created on first use, then updated in place).
    /// \remarks Unlike AdvanceFrameAndUpdateGpuTexture() this decodes nothing and keeps one texture
    /// instead of one per frame. Call it on the thread that owns the device (the UI thread for
    /// D3DImage).
    /// \param pixels Width * height * 4 bytes of BGRA premultiplied pixels.
    /// \param byteCount Number of bytes at pixels; must cover the whole canvas.
    /// \return true if the texture was updated.
    bool UploadGpuPixels(const uint8_t* pixels, size_t byteCount);

    /// \brief Gets the native pointer of the streaming texture (the surface to show now).
    /// \return Native texture pointer, or nullptr before the first UploadGpuPixels().
    void* GetGpuStreamTexturePtr() const;

   private:
    class Impl;
    std::unique_ptr<Impl> _pImpl;  ///< Opaque implementation (Pimpl pattern)
};

}  // namespace GifBolt
