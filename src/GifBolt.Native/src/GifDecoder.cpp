// SPDX-License-Identifier: MIT
// SPDX-FileCopyrightText: 2026 GifBolt Contributors

#include "GifDecoder.h"

#include "DebugLog.h"
#include "IDeviceCommandContext.h"
#include "ITexture.h"
#include "PixelConversion.h"
#include "DummyDeviceCommandContext.h"
#if defined(__APPLE__)
#include "MetalDeviceCommandContext.h"
#endif
#ifdef _WIN32
#include "D3D11DeviceCommandContext.h"
#include "D3D9ExDeviceCommandContext.h"
#include <windows.h>
#endif
#include <gif_lib.h>

#include <algorithm>
#include <atomic>
#include <cmath>
#include <cstring>
#include <fstream>
#include <mutex>
#include <stdexcept>
#include <thread>
#include <unordered_map>

namespace GifBolt
{

namespace
{
/// Separable-kernel resampling shared by Bicubic and Lanczos: weights the (hi - lo + 1)^2
/// source neighbourhood around each target pixel with weight(distance) per axis.
template <typename WeightFn>
void ResampleKernel(const uint8_t* source, uint32_t sourceWidth, uint32_t sourceHeight,
                    uint8_t* target, uint32_t targetWidth, uint32_t targetHeight, float xRatio,
                    float yRatio, int lo, int hi, WeightFn weight)
{
    for (uint32_t y = 0; y < targetHeight; ++y)
    {
        for (uint32_t x = 0; x < targetWidth; ++x)
        {
            const float srcX = x * xRatio;
            const float srcY = y * yRatio;
            const int x0 = static_cast<int>(srcX);
            const int y0 = static_cast<int>(srcY);
            const float dx = srcX - x0;
            const float dy = srcY - y0;

            float result[4] = {0.0f, 0.0f, 0.0f, 0.0f};
            float weightSum = 0.0f;

            for (int j = lo; j <= hi; ++j)
            {
                for (int i = lo; i <= hi; ++i)
                {
                    const int sx = std::min(std::max(x0 + i, 0), static_cast<int>(sourceWidth) - 1);
                    const int sy = std::min(std::max(y0 + j, 0), static_cast<int>(sourceHeight) - 1);
                    const float w = weight(i - dx) * weight(j - dy);

                    const uint32_t srcIdx = (sy * sourceWidth + sx) * 4;
                    for (int c = 0; c < 4; ++c)
                    {
                        result[c] += source[srcIdx + c] * w;
                    }
                    weightSum += w;
                }
            }

            const uint32_t dstIdx = (y * targetWidth + x) * 4;
            if (weightSum > 0.0f)
            {
                for (int c = 0; c < 4; ++c)
                {
                    target[dstIdx + c] = static_cast<uint8_t>(
                        std::min(std::max(result[c] / weightSum, 0.0f), 255.0f));
                }
            }
        }
    }
}

/// Rectangle, timing and disposal of one GIF frame, read from its image descriptor and Graphics Control Extension.
struct FrameInfo
{
    uint32_t width = 0;
    uint32_t height = 0;
    uint32_t offsetX = 0;
    uint32_t offsetY = 0;
    uint32_t delayMs = 10;  ///< GIF standard minimum when no extension is present
    DisposalMethod disposal = DisposalMethod::None;
    int32_t transparentIndex = -1;
};

FrameInfo ReadFrameInfo(const GifSourceFrame& frame, uint32_t minDelayMs)
{
    FrameInfo info;
    info.width = frame.width;
    info.height = frame.height;
    info.offsetX = frame.offsetX;
    info.offsetY = frame.offsetY;
    info.disposal = frame.disposal;
    info.transparentIndex = frame.transparentIndex;
    if (frame.delayCentiseconds >= 0)
    {
        info.delayMs = static_cast<uint32_t>(std::max(frame.delayCentiseconds * 10, static_cast<int>(minDelayMs)));
    }
    return info;
}

/// 256 palette entries, opaque (0xAABBGGRR); opaque black past the end of the map or without one.
std::vector<uint32_t> ToPalette(const ColorMapObject* colorMap)
{
    std::vector<uint32_t> palette(256, 0xFF000000u);
    for (int i = 0; colorMap != nullptr && i < colorMap->ColorCount && i < 256; ++i)
    {
        const GifColorType& color = colorMap->Colors[i];
        palette[i] = 0xFF000000u | (static_cast<uint32_t>(color.Blue) << 16) |
                     (static_cast<uint32_t>(color.Green) << 8) | color.Red;
    }
    return palette;
}

struct MemoryBufferContext
{
    const uint8_t* data = nullptr;
    size_t length = 0;
    size_t offset = 0;
};

int ReadFromMemory(GifFileType* gif, GifByteType* destination, int size)
{
    if ((gif == nullptr) || (destination == nullptr) || (size <= 0))
    {
        return GIF_ERROR;
    }

    auto* context = static_cast<MemoryBufferContext*>(gif->UserData);
    if (context == nullptr)
    {
        return GIF_ERROR;
    }

    size_t requested = static_cast<size_t>(size);
    size_t remaining = 0;
    if (context->offset <= context->length)
    {
        remaining = context->length - context->offset;
    }

    size_t toCopy = std::min(requested, remaining);
    if (toCopy == 0)
    {
        return 0;  // EOF
    }

    std::memcpy(destination, context->data + context->offset, toCopy);
    context->offset += toCopy;
    return static_cast<int>(toCopy);
}

/// Opens giflib over bytes read through context (which must outlive the handle); reads the screen descriptor.
GifFileType* OpenMemoryGif(MemoryBufferContext& context)
{
    int error = 0;
    return DGifOpen(static_cast<void*>(&context), &ReadFromMemory, &error);
}

/// Indexes a GIF without decoding its rasters: frame rectangles, timing, palettes and where each
/// image starts. Returns nullptr when the header is unreadable or no frame is found.
std::shared_ptr<GifSource> ScanGif(std::vector<uint8_t> bytes)
{
    auto source = std::make_shared<GifSource>();
    source->bytes = std::move(bytes);
    MemoryBufferContext context{source->bytes.data(), source->bytes.size(), 0};
    GifFileType* gif = OpenMemoryGif(context);
    if (gif == nullptr)
    {
        return nullptr;
    }
    struct Closer
    {
        GifFileType* gif;
        ~Closer()
        {
            int error = 0;
            DGifCloseFile(gif, &error);
        }
    } closer{gif};

    source->width = static_cast<uint32_t>(gif->SWidth);
    source->height = static_cast<uint32_t>(gif->SHeight);
    if (gif->SColorMap && gif->SBackGroundColor < gif->SColorMap->ColorCount)
    {
        const GifColorType& bgColor = gif->SColorMap->Colors[gif->SBackGroundColor];
        source->backgroundColor = 0xFF000000 | (bgColor.Blue << 16) | (bgColor.Green << 8) | bgColor.Red;
    }
    source->globalPalette = ToPalette(gif->SColorMap);

    GifSourceFrame pending;  // A Graphics Control Extension applies to the image that follows it
    GifRecordType type = UNDEFINED_RECORD_TYPE;
    while (type != TERMINATE_RECORD_TYPE)
    {
        // A truncated or damaged tail keeps the frames read so far
        if (DGifGetRecordType(gif, &type) == GIF_ERROR)
        {
            break;
        }

        if (type == IMAGE_DESC_RECORD_TYPE)
        {
            GifSourceFrame frame = std::move(pending);
            pending = GifSourceFrame{};
            frame.descriptorOffset = context.offset;
            if (DGifGetImageHeader(gif) == GIF_ERROR)
            {
                break;
            }
            frame.offsetX = static_cast<uint32_t>(gif->Image.Left);
            frame.offsetY = static_cast<uint32_t>(gif->Image.Top);
            frame.width = static_cast<uint32_t>(gif->Image.Width);
            frame.height = static_cast<uint32_t>(gif->Image.Height);
            frame.interlaced = gif->Image.Interlace;
            if (gif->Image.ColorMap != nullptr)
            {
                frame.palette = ToPalette(gif->Image.ColorMap);
            }

            // Skip the compressed raster block by block, without decoding it
            int codeSize = 0;
            GifByteType* block = nullptr;
            bool ok = DGifGetCode(gif, &codeSize, &block) != GIF_ERROR;
            while (ok && block != nullptr)
            {
                ok = DGifGetCodeNext(gif, &block) != GIF_ERROR;
            }
            if (!ok)
            {
                break;
            }
            source->frames.push_back(std::move(frame));
        }
        else if (type == EXTENSION_RECORD_TYPE)
        {
            int code = 0;
            GifByteType* ext = nullptr;  // ext[0] = block length, data from ext[1]
            if (DGifGetExtension(gif, &code, &ext) == GIF_ERROR)
            {
                break;
            }
            if (ext != nullptr && code == GRAPHICS_EXT_FUNC_CODE && ext[0] >= 4)
            {
                // Packed field: bits 2-4 = disposal method, bit 0 = transparent color flag
                const uint8_t packed = ext[1];
                pending.disposal = static_cast<DisposalMethod>((packed >> 2) & 0x07);
                pending.delayCentiseconds = (ext[3] << 8) | ext[2];
                if (packed & 0x01)
                {
                    pending.transparentIndex = ext[4];
                    source->hasTransparency = true;
                }
            }
            else if (ext != nullptr && code == APPLICATION_EXT_FUNC_CODE && ext[0] >= 11 &&
                     std::memcmp(ext + 1, "NETSCAPE2.0", 11) == 0)
            {
                source->looping = true;
            }
            bool ok = true;
            while (ok && ext != nullptr)
            {
                ok = DGifGetExtensionNext(gif, &ext) != GIF_ERROR;
            }
            if (!ok)
            {
                break;
            }
        }
    }

    if (source->frames.empty())
    {
        return nullptr;
    }
    source->frameCount = static_cast<uint32_t>(source->frames.size());
    return source;
}
}  // namespace

class GifDecoder::Impl
{
   public:
    enum class SourceKind
    {
        None = 0,
        File = 1,
        Memory = 2
    };

    // Lazy frame caching: store only N frames instead of all frames
    std::atomic<uint32_t> MAX_CACHED_FRAMES{2};  ///< Maximum frames to cache in memory (a sequential pass reads each frame a few times in a row, never later)
    std::vector<std::shared_ptr<const GifFrame>> _frameCache;  ///< LRU cache for decoded frames (shared so callers keep a frame the cache evicts)
    std::vector<uint32_t> _cachedFrameIndices;  ///< Indices of frames in cache (for LRU tracking)
    int64_t _lastComposed = -1;  ///< Index of the frame _canvas currently shows, -1 when the canvas is blank
    std::vector<uint32_t> _canvas;    ///< Accumulated canvas for frame composition
    DisposalMethod _previousDisposal = DisposalMethod::None;  ///< Previous frame disposal
    uint32_t _prevFrameWidth = 0;
    uint32_t _prevFrameHeight = 0;
    uint32_t _prevFrameOffsetX = 0;
    uint32_t _prevFrameOffsetY = 0;
    std::atomic<uint32_t> _minFrameDelayMs{10};  ///< Délai minimal configurable (atomic: set from any thread, read by the decode and prefetch threads)
    std::vector<uint32_t> _previousCanvas;  ///< Saved canvas for RestorePrevious
    uint32_t _width = 0;
    uint32_t _height = 0;
    uint32_t _backgroundColor = 0xFF000000;  ///< Default: opaque black
    bool _looping = false;
    bool _hasTransparency = false;  ///< Any frame has a GCE transparent index; set once before publish
    std::vector<uint8_t> _bgraPremultipliedCache;  ///< Cache for BGRA premultiplied pixels
    std::vector<uint8_t> _scaledCache;             ///< Scaled output of GetFramePixelsBGRA32PremultipliedScaled (per decoder)
    std::shared_ptr<Renderer::IDeviceCommandContext> _deviceContext;  ///< GPU context for scaling
    std::unordered_map<uint32_t, std::shared_ptr<Renderer::ITexture>> _textureCache;  ///< GPU texture cache per frame
    std::shared_ptr<Renderer::ITexture> _streamTexture;  ///< The single texture UploadGpuPixels updates in place

    /// Uploads BGRA premultiplied pixels for a frame, creating and caching its texture on first use.
    bool UploadTexture(uint32_t frameIndex, const uint8_t* pixels)
    {
        const size_t byteCount = static_cast<size_t>(_width) * _height * 4;
        auto it = _textureCache.find(frameIndex);
        if (it == _textureCache.end() || !it->second)
        {
            if (!_deviceContext)
            {
                GifBolt::DebugLog("[UpdateGpuTexture] ERROR: No device context for frame %u\n", frameIndex);
                return false;
            }
            auto texture = _deviceContext->CreateTexture(_width, _height, pixels, byteCount);
            if (!texture)
            {
                GifBolt::DebugLog("[UpdateGpuTexture] ERROR: CreateTexture failed for frame %u\n", frameIndex);
                return false;
            }
            it = _textureCache.insert_or_assign(frameIndex, texture).first;
        }
        return it->second->Update(pixels, byteCount);
    }

    // Background loading support.
    //
    // Threading contract. LoadFromCurrentSource fills _width, _height and _backgroundColor, then
    // starts the scan thread. That thread alone writes _source, _frameCount, _looping,
    // _canvas and the frame cache, and its very last action is the release store of
    // _slurpComplete (set on every exit path, failure included). A reader either sees
    // _slurpComplete with an acquire load, which makes all of that visible and is lock-free from
    // then on, or joins the thread (WaitForSlurp). _width, _height and _backgroundColor are
    // immutable once Load* returned and need no wait. Load*, AttachSource and destruction must not
    // run concurrently with readers.
    std::shared_ptr<GifSource> _source;  ///< Indexed GIF, shared with decoders created from the same source
    GifFileType* _reader = nullptr;      ///< This decoder's giflib handle over _source->bytes; opened on first decode, used under _decodeMutex
    MemoryBufferContext _readerContext;  ///< Read position of _reader
    std::vector<uint8_t> _raster;        ///< Palette indices of the frame being composed, reused across frames
    uint32_t _frameCount = 0;     ///< Total number of frames
    std::string _filePath;        ///< Stored for background loading

    std::thread _backgroundLoader;            ///< Background thread that indexes the GIF (ScanGif)
    std::mutex _joinMutex;                    ///< Serializes joins of the slurp thread (load and share can race)
    std::atomic<bool> _slurpComplete{false};  ///< Slurp thread finished (success or failure): publishes its writes (release/acquire)
    std::atomic<bool> _slurpFailed{false};    ///< Whether indexing the GIF failed

    std::mutex _decodeMutex;                  ///< Protect frame decoding state

    // Async prefetching support
    std::atomic<bool> _prefetchingEnabled{true};      ///< Enable/disable prefetching
    std::atomic<uint32_t> _currentPlaybackFrame{0};   ///< Current frame being displayed
    std::thread _prefetchThread;                      ///< Background thread for frame prefetching
    std::atomic<bool> _prefetchThreadRunning{false};  ///< Prefetch thread active
    std::mutex _prefetchMutex;                        ///< Protect prefetch state
    static constexpr uint32_t PREFETCH_AHEAD = 5;     ///< Number of frames to decode ahead

    // GPU rendering frame management
    int32_t _gpuRenderFrame{0};                       ///< Current frame index for GPU rendering (handles looping)

    SourceKind _sourceKind = SourceKind::None;  ///< Current source type
    std::vector<uint8_t> _memoryData;           ///< Memory-backed GIF bytes

    bool LoadGif(const std::string& filePath);
    bool LoadGifFromMemory(const uint8_t* data, size_t length);
    bool LoadFromCurrentSource();
    void ResetState();                             ///< Drop the current GIF and every cache
    bool AttachSource(std::shared_ptr<GifSource> source);
    GifFileType* OpenGif(int& error, std::shared_ptr<void>& userDataHolder);
    void BackgroundSlurp();                        ///< Background thread function
    void WaitForSlurp();                           ///< Wait for the slurp results to be published (lock-free once they are)
    void JoinLoader();                             ///< Join the slurp thread, whether or not it published
    void ComposeUpTo(uint32_t frameIndex);  ///< Bring _canvas to frameIndex; caller holds _decodeMutex
    void ResetComposition();  ///< Blank _canvas and disposal state; caller holds _decodeMutex
    void DecodeFrame(uint32_t frameIndex);
    bool ReadRaster(const GifSourceFrame& frame);  ///< LZW-decode one frame into _raster; caller holds _decodeMutex
    void CloseReader();
    void ComposeFrame(const uint8_t* raster, const FrameInfo& info, const uint32_t* palette,
                      std::vector<uint32_t>& canvas);

    /// \brief Retrieve a frame from cache, loading if necessary.
    /// Uses LRU eviction to maintain memory bounds.
    std::shared_ptr<const GifFrame> GetOrDecodeFrame(uint32_t frameIndex);

    // Async prefetching methods
    void StartPrefetching(uint32_t startFrame);  ///< Start background prefetch
    void StopPrefetching();                      ///< Stop background prefetch thread
    void PrefetchLoop();                         ///< Prefetch thread worker function

    /// \brief Gets or creates a GPU texture for the specified frame.
    /// \param frameIndex The frame index.
    /// \return Shared pointer to the texture, or nullptr if unavailable.
    std::shared_ptr<Renderer::ITexture> GetOrCreateTexture(uint32_t frameIndex);

    ~Impl()
    {
        // Stop prefetch thread first
        this->StopPrefetching();

        // Clear texture cache before destroying device context
        _textureCache.clear();
        _streamTexture.reset();

        // Reset device context to release GPU resources
        _deviceContext.reset();

        this->JoinLoader();
        this->CloseReader();
        this->_source.reset();
    }
};

void GifDecoder::Impl::CloseReader()
{
    if (this->_reader != nullptr)
    {
        int error = 0;
        DGifCloseFile(this->_reader, &error);
        this->_reader = nullptr;
    }
}

bool GifDecoder::Impl::ReadRaster(const GifSourceFrame& frame)
{
    if (this->_reader == nullptr)
    {
        this->_readerContext = MemoryBufferContext{this->_source->bytes.data(), this->_source->bytes.size(), 0};
        this->_reader = OpenMemoryGif(this->_readerContext);
        if (this->_reader == nullptr)
        {
            return false;
        }
    }

    // Jump to the frame's image descriptor; DGifGetImageHeader reads it and starts the LZW decoder
    this->_readerContext.offset = frame.descriptorOffset;
    if (DGifGetImageHeader(this->_reader) == GIF_ERROR)
    {
        return false;
    }

    const size_t width = frame.width;
    this->_raster.resize(width * frame.height);
    if (this->_raster.empty())
    {
        return true;
    }

    if (!frame.interlaced)
    {
        return DGifGetLine(this->_reader, this->_raster.data(), static_cast<int>(this->_raster.size())) != GIF_ERROR;
    }

    // Interlaced rows come in four passes: every 8th from 0, every 8th from 4, every 4th from 2, every 2nd from 1
    static const uint32_t start[] = {0, 4, 2, 1};
    static const uint32_t step[] = {8, 8, 4, 2};
    for (int pass = 0; pass < 4; ++pass)
    {
        for (uint32_t y = start[pass]; y < frame.height; y += step[pass])
        {
            if (DGifGetLine(this->_reader, this->_raster.data() + y * width, static_cast<int>(width)) == GIF_ERROR)
            {
                return false;
            }
        }
    }
    return true;
}

bool GifDecoder::Impl::LoadGif(const std::string& filePath)
{
    this->_sourceKind = SourceKind::File;
    this->_filePath = filePath;
    this->_memoryData.clear();
    return this->LoadFromCurrentSource();
}

bool GifDecoder::Impl::LoadGifFromMemory(const uint8_t* data, size_t length)
{
    if ((data == nullptr) || (length == 0))
    {
        return false;
    }

    this->_sourceKind = SourceKind::Memory;
    this->_filePath.clear();
    this->_memoryData.assign(data, data + length);
    return this->LoadFromCurrentSource();
}

GifFileType* GifDecoder::Impl::OpenGif(int& error, std::shared_ptr<void>& userDataHolder)
{
    switch (this->_sourceKind)
    {
        case SourceKind::File:
            return DGifOpenFileName(this->_filePath.c_str(), &error);

        case SourceKind::Memory:
        {
            if (this->_memoryData.empty())
            {
                return nullptr;
            }

            auto context = std::make_shared<MemoryBufferContext>();
            context->data = this->_memoryData.data();
            context->length = this->_memoryData.size();
            context->offset = 0;

            GifFileType* gif =
                DGifOpen(static_cast<void*>(context.get()), &ReadFromMemory, &error);
            if (gif != nullptr)
            {
                gif->UserData = context.get();
                userDataHolder = context;
            }

            return gif;
        }

        default:
            return nullptr;
    }
}

void GifDecoder::Impl::ResetState()
{
    this->StopPrefetching();
    this->JoinLoader();

    this->CloseReader();
    this->_source.reset();
    this->_frameCache.clear();
    this->_cachedFrameIndices.clear();
    this->_lastComposed = -1;
    this->_canvas.clear();
    this->_bgraPremultipliedCache.clear();
    this->_looping = false;
    this->_hasTransparency = false;
    this->_frameCount = 0;
    this->_width = 0;
    this->_height = 0;
    this->_slurpComplete = false;
    this->_slurpFailed = false;
}

bool GifDecoder::Impl::AttachSource(std::shared_ptr<GifSource> source)
{
    if (!source || source->frames.empty())
    {
        return false;
    }

    this->ResetState();
    this->_sourceKind = SourceKind::None;
    this->_filePath.clear();
    this->_memoryData.clear();
    this->_source = source;
    this->_frameCount = source->frameCount;
    this->_width = source->width;
    this->_height = source->height;
    this->_backgroundColor = source->backgroundColor;
    this->_looping = source->looping;
    this->_hasTransparency = source->hasTransparency;
    this->_lastComposed = -1;
    this->_canvas.assign(static_cast<size_t>(this->_width) * this->_height, 0x00000000);
    this->_slurpComplete.store(true, std::memory_order_release);
    return true;
}

bool GifDecoder::Impl::LoadFromCurrentSource()
{
    if (this->_sourceKind == SourceKind::None)
    {
        return false;
    }

    this->ResetState();

    int error = 0;
    std::shared_ptr<void> headerUserData;
    GifFileType* tempGif = this->OpenGif(error, headerUserData);

    if (tempGif == nullptr)
    {
        return false;
    }

    this->_width = tempGif->SWidth;
    this->_height = tempGif->SHeight;

    if (tempGif->SColorMap && tempGif->SBackGroundColor < tempGif->SColorMap->ColorCount)
    {
        const GifColorType& bgColor = tempGif->SColorMap->Colors[tempGif->SBackGroundColor];
        this->_backgroundColor =
            0xFF000000 | (bgColor.Blue << 16) | (bgColor.Green << 8) | bgColor.Red;
    }
    else
    {
        this->_backgroundColor = 0x00000000;
    }

    DGifCloseFile(tempGif, &error);
    headerUserData.reset();

    this->_backgroundLoader = std::thread(&Impl::BackgroundSlurp, this);

    return true;
}

void GifDecoder::Impl::BackgroundSlurp()
{
    // Last action on every path: publishes everything this thread wrote (readers acquire-load it)
    struct Publish
    {
        std::atomic<bool>& flag;
        ~Publish() { flag.store(true, std::memory_order_release); }
    } publish{this->_slurpComplete};

    // The compressed bytes stay in memory (shared by every decoder of this GIF); rasters are decoded per frame
    std::vector<uint8_t> bytes;
    if (this->_sourceKind == SourceKind::Memory)
    {
        bytes = std::move(this->_memoryData);
    }
    else if (this->_sourceKind == SourceKind::File)
    {
        std::ifstream file(this->_filePath, std::ios::binary);
        bytes.assign(std::istreambuf_iterator<char>(file), std::istreambuf_iterator<char>());
    }

    auto source = bytes.empty() ? nullptr : ScanGif(std::move(bytes));
    if (!source)
    {
        this->_slurpFailed = true;
        return;
    }

    // Results are visible to readers only through the release store of _slurpComplete (see Publish).
    // Width, height and background colour were read from the header before this thread started.
    source->width = this->_width;
    source->height = this->_height;
    source->backgroundColor = this->_backgroundColor;
    this->_frameCount = source->frameCount;
    this->_looping = source->looping;
    this->_hasTransparency = source->hasTransparency;
    this->_source = std::move(source);

    // Initialize frame storage: use LRU cache instead of storing all frames
    this->_lastComposed = -1;
    this->_frameCache.clear();
    this->_cachedFrameIndices.clear();
    this->_canvas.resize(static_cast<size_t>(this->_width) * this->_height, 0x00000000);
}

void GifDecoder::Impl::JoinLoader()
{
    std::lock_guard<std::mutex> lock(this->_joinMutex);
    if (this->_backgroundLoader.joinable())
    {
        this->_backgroundLoader.join();
    }
}

void GifDecoder::Impl::WaitForSlurp()
{
    // Hot path (frame delay and pixel reads every tick): one acquire load, no lock
    if (this->_slurpComplete.load(std::memory_order_acquire))
    {
        return;
    }
    this->JoinLoader();
}

void GifDecoder::Impl::ResetComposition()
{
    // Transparent, not the GIF background colour: renderers compose over their own background.
    std::fill(this->_canvas.begin(), this->_canvas.end(), 0x00000000);
    this->_previousDisposal = DisposalMethod::None;
    this->_previousCanvas.clear();
    this->_prevFrameWidth = 0;
    this->_prevFrameHeight = 0;
    this->_prevFrameOffsetX = 0;
    this->_prevFrameOffsetY = 0;
    this->_lastComposed = -1;
}

void GifDecoder::Impl::ComposeUpTo(uint32_t frameIndex)
{
    // Frames compose onto one canvas, each on top of the previous one (disposal methods).
    // The canvas can only move forward: any other request restarts from a blank canvas.
    if (this->_lastComposed == static_cast<int64_t>(frameIndex))
    {
        return;
    }

    if (this->_lastComposed > static_cast<int64_t>(frameIndex))
    {
        this->ResetComposition();
    }

    for (int64_t i = this->_lastComposed + 1; i <= static_cast<int64_t>(frameIndex); ++i)
    {
        this->DecodeFrame(static_cast<uint32_t>(i));
        this->_lastComposed = i;
    }
}

std::shared_ptr<const GifFrame> GifDecoder::Impl::GetOrDecodeFrame(uint32_t frameIndex)
{
    // Wait for background slurp to complete
    this->WaitForSlurp();

    std::lock_guard<std::mutex> lock(this->_decodeMutex);

    // Check if frame is already in cache
    for (size_t i = 0; i < this->_cachedFrameIndices.size(); ++i)
    {
        if (this->_cachedFrameIndices[i] == frameIndex)
        {
            // Move to end (most recently used)
            std::rotate(this->_cachedFrameIndices.begin() + i,
                       this->_cachedFrameIndices.begin() + i + 1,
                       this->_cachedFrameIndices.end());
            std::rotate(this->_frameCache.begin() + i,
                       this->_frameCache.begin() + i + 1,
                       this->_frameCache.end());
            return this->_frameCache.back();
        }
    }

    // Frame not in cache: compose the canvas up to it (from a blank canvas when it is not the next one)
    GifFrame newFrame;
    if (!this->_slurpFailed && this->_source && frameIndex < this->_frameCount)
    {
        this->ComposeUpTo(frameIndex);


        // Copy pixel data
        newFrame.width = this->_width;      // Full canvas width for composed frame
        newFrame.height = this->_height;    // Full canvas height for composed frame
        newFrame.offsetX = 0;               // Composed frame is already on full canvas
        newFrame.offsetY = 0;               // Composed frame is already on full canvas
        newFrame.transparentIndex = -1;
        newFrame.disposal = DisposalMethod::None;

        newFrame.delayMs = ReadFrameInfo(this->_source->frames[frameIndex], this->_minFrameDelayMs).delayMs;

        // _canvas is reused across frame compositions, so the cached frame gets its own copy
        newFrame.pixels = std::vector<uint32_t>(this->_canvas.begin(), this->_canvas.end());
    }

    // Add to cache
    auto cached = std::make_shared<const GifFrame>(std::move(newFrame));
    this->_frameCache.push_back(cached);
    this->_cachedFrameIndices.push_back(frameIndex);

    // Evict least recently used if cache is full
    if (this->_cachedFrameIndices.size() > this->MAX_CACHED_FRAMES)
    {
        this->_frameCache.erase(this->_frameCache.begin());
        this->_cachedFrameIndices.erase(this->_cachedFrameIndices.begin());
    }

    return cached;
}

void GifDecoder::Impl::DecodeFrame(uint32_t frameIndex)
{
    const GifSourceFrame& source = this->_source->frames[frameIndex];
    if (!this->ReadRaster(source))
    {
        // A damaged frame leaves the canvas as it was; the next ones still compose on it
        GifBolt::DebugLog("[DecodeFrame] could not decode frame %u\n", frameIndex);
        return;
    }
    const FrameInfo info = ReadFrameInfo(source, this->_minFrameDelayMs);
    const uint32_t* palette = source.palette.empty() ? this->_source->globalPalette.data() : source.palette.data();

    // The raster is painted straight onto the canvas; the GifBolt frame cache copies the result.
    this->ComposeFrame(this->_raster.data(), info, palette, this->_canvas);
}

void GifDecoder::Impl::ComposeFrame(const uint8_t* raster, const FrameInfo& frame,
                                    const uint32_t* palette, std::vector<uint32_t>& canvas)
{
    // Handle disposal method from previous frame BEFORE compositing new frame
    if (_previousDisposal == DisposalMethod::RestoreBackground)
    {
        // Clear only the area of the previous frame to TRANSPARENT to avoid color bleed
        // (UI composes over app background; GIF logical background color can cause fringing)
        for (uint32_t y = 0; y < _prevFrameHeight; ++y)
        {
            uint32_t canvasY = _prevFrameOffsetY + y;
            if (canvasY >= _height)
            {
                continue;
            }
            for (uint32_t x = 0; x < _prevFrameWidth; ++x)
            {
                uint32_t canvasX = _prevFrameOffsetX + x;
                if (canvasX >= _width)
                {
                    continue;
                }
                uint32_t canvasIndex = canvasY * _width + canvasX;
                canvas[canvasIndex] = 0x00000000;  // fully transparent
            }
        }
    }
    else if (_previousDisposal == DisposalMethod::RestorePrevious)
    {
        // Restore to previous state
        if (!_previousCanvas.empty())
        {
            canvas = _previousCanvas;
        }
    }
    // Note: DoNotDispose and None just leave canvas as-is

    // Save current canvas BEFORE compositing if next frame might need it
    if (frame.disposal == DisposalMethod::RestorePrevious)
    {
        _previousCanvas = canvas;
    }

    // Composite current frame onto canvas. Palette entries are opaque (alpha 255); the transparent
    // index and anything outside the canvas leave the canvas as it is.
    const uint32_t columns = frame.offsetX < _width ? std::min(frame.width, _width - frame.offsetX) : 0;
    for (uint32_t y = 0; y < frame.height && frame.offsetY + y < _height && columns > 0; ++y)
    {
        const GifByteType* row = raster + static_cast<size_t>(y) * frame.width;
        uint32_t* target = canvas.data() + static_cast<size_t>(frame.offsetY + y) * _width + frame.offsetX;
        if (frame.transparentIndex < 0)
        {
            for (uint32_t x = 0; x < columns; ++x)
            {
                target[x] = palette[row[x]];
            }
        }
        else
        {
            const GifByteType transparent = static_cast<GifByteType>(frame.transparentIndex);
            for (uint32_t x = 0; x < columns; ++x)
            {
                if (row[x] != transparent)
                {
                    target[x] = palette[row[x]];
                }
            }
        }
    }

    // Update disposal method for next iteration
    _previousDisposal = frame.disposal;
    // Track current frame rectangle for next RestoreBackground
    _prevFrameWidth = frame.width;
    _prevFrameHeight = frame.height;
    _prevFrameOffsetX = frame.offsetX;
    _prevFrameOffsetY = frame.offsetY;
}

GifDecoder::GifDecoder() : _pImpl(std::make_unique<Impl>())
{
    // No device context - CPU-only decoding
    _pImpl->_deviceContext = nullptr;
}

GifDecoder::GifDecoder(Renderer::Backend backend) : _pImpl(std::make_unique<Impl>())
{
    // Create the device context based on the requested backend
    // NOTE: Backend enum order must match C# GifPlayer.Backend: DUMMY=0, D3D11=1, Metal=2, D3D9Ex=3
    switch (backend)
    {
        case Renderer::Backend::DUMMY:
            this->_pImpl->_deviceContext = std::make_shared<Renderer::DummyDeviceCommandContext>();
            break;

#ifdef _WIN32
        case Renderer::Backend::D3D11:
            this->_pImpl->_deviceContext = std::make_shared<Renderer::D3D11DeviceCommandContext>();
            break;

        case Renderer::Backend::D3D9Ex:
        {
            this->_pImpl->_deviceContext = std::make_shared<Renderer::D3D9ExDeviceCommandContext>();
            break;
        }
#endif

#ifdef __APPLE__
        case Renderer::Backend::Metal:
            this->_pImpl->_deviceContext = std::make_shared<Renderer::MetalDeviceCommandContext>();
            break;
#endif

        default:
            throw std::runtime_error("Unsupported or unavailable backend for this platform");
    }
}

GifDecoder::~GifDecoder() = default;

bool GifDecoder::LoadFromFile(const std::string& filePath)
{
    return _pImpl->LoadGif(filePath);
}

bool GifDecoder::LoadFromMemory(const uint8_t* data, size_t length)
{
    return _pImpl->LoadGifFromMemory(data, length);
}

std::shared_ptr<GifSource> GifDecoder::ShareSource()
{
    _pImpl->WaitForSlurp();
    return _pImpl->_slurpFailed ? nullptr : _pImpl->_source;
}

bool GifDecoder::AttachSource(std::shared_ptr<GifSource> source)
{
    return _pImpl->AttachSource(std::move(source));
}

bool GifDecoder::LoadFromUrl(const std::string& url)
{
    (void)url;
    // NOTE: URL loading with HTTP download will be implemented in a future release.
    // For now, use LoadFromFile() with local file paths.
    return false;
}

uint32_t GifDecoder::GetFrameCount() const
{
    _pImpl->WaitForSlurp();
    return _pImpl->_frameCount;
}

std::shared_ptr<const GifFrame> GifDecoder::GetFrame(uint32_t index) const
{
    _pImpl->WaitForSlurp();
    if (index >= _pImpl->_frameCount)
    {
        throw std::out_of_range("Frame index out of range");
    }
    // Lazy loading with LRU cache - decode only when needed
    return _pImpl->GetOrDecodeFrame(index);
}

uint32_t GifDecoder::GetWidth() const
{
    return _pImpl->_width;
}

uint32_t GifDecoder::GetHeight() const
{
    return _pImpl->_height;
}

bool GifDecoder::IsLooping() const
{
    _pImpl->WaitForSlurp();  // _looping is read from the GIF by the slurp thread
    return _pImpl->_looping;
}

uint32_t GifDecoder::GetBackgroundColor() const
{
    return _pImpl->_backgroundColor;
}

bool GifDecoder::HasTransparency() const
{
    if (!_pImpl)
    {
        return false;
    }
    _pImpl->WaitForSlurp();
    // Computed once when the load was published
    return _pImpl->_slurpFailed ? false : _pImpl->_hasTransparency;
}

void GifBolt::GifDecoder::SetMinFrameDelayMs(uint32_t minDelayMs)
{
    _pImpl->_minFrameDelayMs = minDelayMs;
}

uint32_t GifBolt::GifDecoder::GetMinFrameDelayMs() const
{
    return _pImpl->_minFrameDelayMs;
}

void GifBolt::GifDecoder::SetMaxCachedFrames(uint32_t maxFrames)
{
    if (maxFrames > 0)
    {
        _pImpl->MAX_CACHED_FRAMES = maxFrames;
    }
}

uint32_t GifBolt::GifDecoder::GetMaxCachedFrames() const
{
    return _pImpl->MAX_CACHED_FRAMES;
}

const uint8_t* GifDecoder::GetFramePixelsBGRA32Premultiplied(uint32_t index)
{
    _pImpl->WaitForSlurp();
    if (index >= _pImpl->_frameCount)
    {
        return nullptr;
    }

    // Get frame from LRU cache (lazy loading)
    const auto frame = _pImpl->GetOrDecodeFrame(index);

    // Check if frame has pixel data
    if (frame->pixels.empty())
    {
        return nullptr;
    }

    const size_t pixelCount = frame->pixels.size();
    const size_t byteCount = pixelCount * 4;

    // Resize cache if needed
    if (_pImpl->_bgraPremultipliedCache.size() != byteCount)
    {
        _pImpl->_bgraPremultipliedCache.resize(byteCount);
    }

    // Convert RGBA to BGRA with premultiplied alpha in one pass
    const uint8_t* sourceRGBA = reinterpret_cast<const uint8_t*>(frame->pixels.data());
    Renderer::PixelFormats::ConvertRGBAToBGRAPremultiplied(
        sourceRGBA, _pImpl->_bgraPremultipliedCache.data(), pixelCount);

    return _pImpl->_bgraPremultipliedCache.data();
}

uint32_t GifDecoder::GetFrameDelayMs(uint32_t index) const
{
    _pImpl->WaitForSlurp();
    if (_pImpl->_slurpFailed || !_pImpl->_source || index >= _pImpl->_frameCount)
    {
        return 0;
    }
    return ReadFrameInfo(_pImpl->_source->frames[index], _pImpl->_minFrameDelayMs).delayMs;
}

bool GifDecoder::ReadFrameBGRA32Premultiplied(uint32_t index, int32_t basis, FrameRegion& region,
                                              const std::function<uint8_t*(size_t)>& allocate)
{
    return ReadFrameBGRA32PremultipliedScaled(index, basis, 0, 0, region, allocate);
}

namespace
{
/// Overlap of the source pixel i with the span [a, b).
inline float Overlap(uint32_t i, double a, double b)
{
    return static_cast<float>(std::min(static_cast<double>(i) + 1.0, b) -
                              std::max(static_cast<double>(i), a));
}

/// Writes the area average of the source rows into the target rectangle [tx0, tx1) x [ty0, ty1)
/// of a canvas scaled from srcW x srcH to dstW x dstH. source is straight RGBA.
///
/// Per target row the covered source rows are premultiplied and summed (weighted by how much of the
/// row falls in the target row) into one row of column sums; the columns are then reduced with
/// weights computed once per call. So a source pixel costs one conversion and one multiply-add, and
/// only the target pixels do the horizontal work.
void AreaAverageRegion(const uint32_t* source, uint32_t srcW, uint32_t srcH, uint32_t dstW,
                       uint32_t dstH, uint32_t tx0, uint32_t ty0, uint32_t tx1, uint32_t ty1,
                       uint8_t* target)
{
    struct Span
    {
        uint32_t first;   // first source column, relative to sx0
        uint32_t count;   // source columns
        uint32_t weight;  // index of the first weight
    };

    const double fx = static_cast<double>(srcW) / dstW;
    const double fy = static_cast<double>(srcH) / dstH;
    const uint32_t rw = tx1 - tx0;
    const uint32_t sx0 = static_cast<uint32_t>(std::floor(tx0 * fx));
    const uint32_t sx1 = std::min(srcW, static_cast<uint32_t>(std::ceil(tx1 * fx)));
    const size_t columns = sx1 - sx0;

    // Per-thread scratch, grown once: a decode allocates nothing after the first frame.
    thread_local std::vector<uint8_t> srcRow;
    thread_local std::vector<float> colSum;
    thread_local std::vector<Span> spans;
    thread_local std::vector<float> weights;
    srcRow.resize(columns * 4);
    colSum.resize(columns * 4);
    spans.resize(rw);
    weights.clear();

    // The horizontal weights carry the normalisation: the sum of every target pixel's weights times
    // the sum of its row weights is fx * fy.
    const float norm = static_cast<float>(1.0 / (fx * fy));
    for (uint32_t tx = tx0; tx < tx1; ++tx)
    {
        const double xa = tx * fx;
        const double xb = std::min(static_cast<double>(srcW), (tx + 1) * fx);
        const uint32_t i0 = static_cast<uint32_t>(std::floor(xa));
        const uint32_t i1 = std::min(srcW, static_cast<uint32_t>(std::ceil(xb)));
        spans[tx - tx0] = {i0 - sx0, i1 - i0, static_cast<uint32_t>(weights.size())};
        for (uint32_t i = i0; i < i1; ++i)
        {
            weights.push_back(Overlap(i, xa, xb) * norm);
        }
    }

    const size_t sumCount = columns * 4;
    for (uint32_t ty = ty0; ty < ty1; ++ty)
    {
        const double ya = ty * fy;
        const double yb = std::min(static_cast<double>(srcH), (ty + 1) * fy);
        const uint32_t sy0 = static_cast<uint32_t>(std::floor(ya));
        const uint32_t sy1 = std::min(srcH, static_cast<uint32_t>(std::ceil(yb)));
        std::fill(colSum.begin(), colSum.end(), 0.0f);
        float* sum = colSum.data();
        for (uint32_t sy = sy0; sy < sy1; ++sy)
        {
            const float wy = Overlap(sy, ya, yb);
            if (wy <= 0.0f)
            {
                continue;
            }
            Renderer::PixelFormats::ConvertRGBAToBGRAPremultipliedChunk(
                reinterpret_cast<const uint8_t*>(source + static_cast<size_t>(sy) * srcW + sx0),
                srcRow.data(), 0, columns);
            const uint8_t* row = srcRow.data();
            for (size_t k = 0; k < sumCount; ++k)
            {
                sum[k] += wy * row[k];
            }
        }

        uint8_t* dst = target + static_cast<size_t>(ty - ty0) * rw * 4;
        for (uint32_t t = 0; t < rw; ++t)
        {
            const Span span = spans[t];
            const float* w = &weights[span.weight];
            const float* column = sum + static_cast<size_t>(span.first) * 4;
            float b = 0.0f, g = 0.0f, r = 0.0f, a = 0.0f;
            for (uint32_t i = 0; i < span.count; ++i, column += 4)
            {
                b += w[i] * column[0];
                g += w[i] * column[1];
                r += w[i] * column[2];
                a += w[i] * column[3];
            }
            dst[t * 4 + 0] = static_cast<uint8_t>(std::min(255.0f, b + 0.5f));
            dst[t * 4 + 1] = static_cast<uint8_t>(std::min(255.0f, g + 0.5f));
            dst[t * 4 + 2] = static_cast<uint8_t>(std::min(255.0f, r + 0.5f));
            dst[t * 4 + 3] = static_cast<uint8_t>(std::min(255.0f, a + 0.5f));
        }
    }
}
}  // namespace

bool GifDecoder::ReadFrameBGRA32PremultipliedScaled(uint32_t index, int32_t basis,
                                                    uint32_t targetWidth, uint32_t targetHeight,
                                                    FrameRegion& region,
                                                    const std::function<uint8_t*(size_t)>& allocate)
{
    _pImpl->WaitForSlurp();
    Impl& impl = *_pImpl;
    if (impl._slurpFailed || !impl._source || index >= impl._frameCount)
    {
        return false;
    }

    std::lock_guard<std::mutex> lock(impl._decodeMutex);

    // A cached frame is used as it is; otherwise the canvas is brought to the frame.
    std::shared_ptr<const GifFrame> cached;
    for (size_t i = 0; i < impl._cachedFrameIndices.size(); ++i)
    {
        if (impl._cachedFrameIndices[i] == index)
        {
            cached = impl._frameCache[i];
            break;
        }
    }
    const uint32_t* source = nullptr;
    if (cached)
    {
        if (cached->pixels.size() != static_cast<size_t>(impl._width) * impl._height)
        {
            return false;
        }
        source = cached->pixels.data();
    }
    else
    {
        impl.ComposeUpTo(index);
        source = impl._canvas.data();
    }

    // Region: the whole canvas, or what the step from frame index - 1 to this frame touched.
    uint32_t left = 0;
    uint32_t top = 0;
    uint32_t right = impl._width;
    uint32_t bottom = impl._height;
    int32_t usedBasis = -1;
    if (basis >= 0 && index > 0 && static_cast<uint32_t>(basis) == index - 1)
    {
        const FrameInfo previous = ReadFrameInfo(impl._source->frames[index - 1], impl._minFrameDelayMs);
        const FrameInfo current = ReadFrameInfo(impl._source->frames[index], impl._minFrameDelayMs);
        // RestorePrevious puts back a whole earlier canvas: no small region then.
        if (previous.disposal != DisposalMethod::RestorePrevious)
        {
            uint32_t l = current.offsetX;
            uint32_t t = current.offsetY;
            uint32_t r = current.offsetX + current.width;
            uint32_t b = current.offsetY + current.height;
            if (previous.disposal == DisposalMethod::RestoreBackground)
            {
                l = std::min(l, previous.offsetX);
                t = std::min(t, previous.offsetY);
                r = std::max(r, previous.offsetX + previous.width);
                b = std::max(b, previous.offsetY + previous.height);
            }
            r = std::min(r, impl._width);
            b = std::min(b, impl._height);
            if (l < r && t < b)
            {
                left = l;
                top = t;
                right = r;
                bottom = b;
                usedBasis = basis;
            }
        }
    }

    // 0 means the native size; a target that is not smaller on either axis is the native size too.
    uint32_t dstW = targetWidth == 0 ? impl._width : std::min(targetWidth, impl._width);
    uint32_t dstH = targetHeight == 0 ? impl._height : std::min(targetHeight, impl._height);
    const bool scaled = dstW != impl._width || dstH != impl._height;
    if (scaled)
    {
        // Outwards: a scaled pixel is touched by the source rows and columns it covers.
        const uint64_t w = impl._width;
        const uint64_t h = impl._height;
        const uint32_t tx0 = static_cast<uint32_t>(left * static_cast<uint64_t>(dstW) / w);
        const uint32_t ty0 = static_cast<uint32_t>(top * static_cast<uint64_t>(dstH) / h);
        const uint32_t tx1 = static_cast<uint32_t>(
            std::min<uint64_t>(dstW, (right * static_cast<uint64_t>(dstW) + w - 1) / w));
        const uint32_t ty1 = static_cast<uint32_t>(
            std::min<uint64_t>(dstH, (bottom * static_cast<uint64_t>(dstH) + h - 1) / h));
        region.x = tx0;
        region.y = ty0;
        region.width = tx1 - tx0;
        region.height = ty1 - ty0;
        region.basis = usedBasis;
        uint8_t* out = allocate(static_cast<size_t>(region.width) * region.height * 4);
        if (out == nullptr)
        {
            return false;
        }
        AreaAverageRegion(source, impl._width, impl._height, dstW, dstH, tx0, ty0, tx1, ty1, out);
        return true;
    }

    region.x = left;
    region.y = top;
    region.width = right - left;
    region.height = bottom - top;
    region.basis = usedBasis;
    const size_t rowBytes = static_cast<size_t>(region.width) * 4;
    uint8_t* target = allocate(rowBytes * region.height);
    if (target == nullptr)
    {
        return false;
    }

    // One thread: a frame is small next to what starting threads costs every frame, and several
    // images decode at once.
    for (uint32_t y = 0; y < region.height; ++y)
    {
        const uint32_t* row = source + static_cast<size_t>(top + y) * impl._width + left;
        Renderer::PixelFormats::ConvertRGBAToBGRAPremultipliedChunk(
            reinterpret_cast<const uint8_t*>(row), target + y * rowBytes, 0, region.width);
    }
    return true;
}

const uint8_t* GifDecoder::GetFramePixelsBGRA32PremultipliedScaled(
    uint32_t index, uint32_t targetWidth, uint32_t targetHeight, uint32_t& outWidth,
    uint32_t& outHeight, ScalingFilter filter)
{
    _pImpl->WaitForSlurp();
    if (index >= _pImpl->_frameCount)
    {
        return nullptr;
    }

    // Get frame from LRU cache (lazy loading)
    const auto frame = _pImpl->GetOrDecodeFrame(index);
    const uint32_t sourceWidth = frame->width;
    const uint32_t sourceHeight = frame->height;

    // If target size matches source, use non-scaled version
    if (targetWidth == sourceWidth && targetHeight == sourceHeight)
    {
        outWidth = sourceWidth;
        outHeight = sourceHeight;
        return this->GetFramePixelsBGRA32Premultiplied(index);
    }

    outWidth = targetWidth;
    outHeight = targetHeight;
    const size_t outputPixelCount = targetWidth * targetHeight;
    const size_t outputByteCount = outputPixelCount * 4;

    // Resize cache if needed (separate from non-scaled cache)
    std::vector<uint8_t>& scaledCache = _pImpl->_scaledCache;
    if (scaledCache.size() != outputByteCount)
    {
        scaledCache.resize(outputByteCount);
    }

    // First, get BGRA premultiplied source (uses existing cache)
    const uint8_t* sourceBGRA = this->GetFramePixelsBGRA32Premultiplied(index);
    if (!sourceBGRA)
    {
        return nullptr;
    }

    // Try GPU scaling first if available
    if (_pImpl->_deviceContext)
    {
        bool gpuSuccess = _pImpl->_deviceContext->ScaleImageGPU(
            sourceBGRA, sourceWidth, sourceHeight, scaledCache.data(), targetWidth, targetHeight,
            static_cast<int>(filter));

        if (gpuSuccess)
        {
            return scaledCache.data();
        }
        // If GPU fails, fall back to CPU
    }

    // CPU scaling implementation based on filter type
    const float xRatio = static_cast<float>(sourceWidth) / targetWidth;
    const float yRatio = static_cast<float>(sourceHeight) / targetHeight;

    switch (filter)
    {
        case ScalingFilter::Nearest:
            // Nearest-neighbor (point sampling) - fastest
            for (uint32_t y = 0; y < targetHeight; ++y)
            {
                for (uint32_t x = 0; x < targetWidth; ++x)
                {
                    const uint32_t srcX = static_cast<uint32_t>(x * xRatio);
                    const uint32_t srcY = static_cast<uint32_t>(y * yRatio);
                    const uint32_t srcIdx = (srcY * sourceWidth + srcX) * 4;
                    const uint32_t dstIdx = (y * targetWidth + x) * 4;

                    scaledCache[dstIdx + 0] = sourceBGRA[srcIdx + 0];
                    scaledCache[dstIdx + 1] = sourceBGRA[srcIdx + 1];
                    scaledCache[dstIdx + 2] = sourceBGRA[srcIdx + 2];
                    scaledCache[dstIdx + 3] = sourceBGRA[srcIdx + 3];
                }
            }
            break;

        case ScalingFilter::Bilinear:
        default:
            // Bilinear interpolation - good balance
            for (uint32_t y = 0; y < targetHeight; ++y)
            {
                for (uint32_t x = 0; x < targetWidth; ++x)
                {
                    const float srcX = x * xRatio;
                    const float srcY = y * yRatio;

                    const uint32_t x0 = static_cast<uint32_t>(srcX);
                    const uint32_t y0 = static_cast<uint32_t>(srcY);
                    const uint32_t x1 = (x0 + 1 < sourceWidth) ? (x0 + 1) : x0;
                    const uint32_t y1 = (y0 + 1 < sourceHeight) ? (y0 + 1) : y0;

                    const float fracX = srcX - x0;
                    const float fracY = srcY - y0;

                    const uint32_t idx00 = (y0 * sourceWidth + x0) * 4;
                    const uint32_t idx10 = (y0 * sourceWidth + x1) * 4;
                    const uint32_t idx01 = (y1 * sourceWidth + x0) * 4;
                    const uint32_t idx11 = (y1 * sourceWidth + x1) * 4;

                    for (int c = 0; c < 4; ++c)
                    {
                        const float v00 = sourceBGRA[idx00 + c];
                        const float v10 = sourceBGRA[idx10 + c];
                        const float v01 = sourceBGRA[idx01 + c];
                        const float v11 = sourceBGRA[idx11 + c];

                        const float vTop = v00 * (1.0f - fracX) + v10 * fracX;
                        const float vBottom = v01 * (1.0f - fracX) + v11 * fracX;
                        const float vFinal = vTop * (1.0f - fracY) + vBottom * fracY;

                        scaledCache[(y * targetWidth + x) * 4 + c] =
                            static_cast<uint8_t>(vFinal + 0.5f);
                    }
                }
            }
            break;

        case ScalingFilter::Bicubic:
        {
            // Catmull-Rom, 4x4 neighbourhood
            auto cubicWeight = [](float x) -> float
            {
                const float a = -0.5f;
                const float absX = std::abs(x);
                if (absX <= 1.0f)
                {
                    return ((a + 2.0f) * absX - (a + 3.0f)) * absX * absX + 1.0f;
                }
                else if (absX < 2.0f)
                {
                    return ((a * absX - 5.0f * a) * absX + 8.0f * a) * absX - 4.0f * a;
                }
                return 0.0f;
            };
            ResampleKernel(sourceBGRA, sourceWidth, sourceHeight, scaledCache.data(), targetWidth,
                           targetHeight, xRatio, yRatio, -1, 2, cubicWeight);
            break;
        }

        case ScalingFilter::Lanczos:
        {
            // Lanczos-3, highest quality
            const float a = 3.0f;
            auto lanczosWeight = [a](float x) -> float
            {
                if (std::abs(x) < 0.001f)
                    return 1.0f;
                if (std::abs(x) >= a)
                    return 0.0f;
                const float pi = 3.14159265359f;
                const float piX = pi * x;
                return a * std::sin(piX) * std::sin(piX / a) / (piX * piX);
            };
            ResampleKernel(sourceBGRA, sourceWidth, sourceHeight, scaledCache.data(), targetWidth,
                           targetHeight, xRatio, yRatio, -3, 3, lanczosWeight);
            break;
        }
    }

    return scaledCache.data();
}

// Async prefetching implementations
void GifDecoder::Impl::StartPrefetching(uint32_t startFrame)
{
    if (!_prefetchingEnabled || _prefetchThreadRunning)
    {
        return;
    }

    _currentPlaybackFrame = startFrame;
    _prefetchThreadRunning = true;
    _prefetchThread = std::thread(&Impl::PrefetchLoop, this);
}

void GifDecoder::Impl::StopPrefetching()
{
    _prefetchThreadRunning = false;
    if (_prefetchThread.joinable())
    {
        _prefetchThread.join();
    }
}

void GifDecoder::Impl::PrefetchLoop()
{
    // _frameCount is written by the slurp thread, and is 0 when no GIF is loaded
    WaitForSlurp();
    while (_prefetchThreadRunning)
    {
        uint32_t currentFrame = _currentPlaybackFrame.load();

        // Prefetch next N frames
        for (uint32_t ahead = 1; ahead <= PREFETCH_AHEAD && _prefetchThreadRunning && _frameCount > 0;
             ++ahead)
        {
            uint32_t targetFrame = (currentFrame + ahead) % _frameCount;

            // Decodes into the frame cache unless it is already there
            GetOrDecodeFrame(targetFrame);
        }

        // Sleep briefly to avoid busy loop
        std::this_thread::sleep_for(std::chrono::milliseconds(10));
    }
}

// Public wrapper methods for prefetch control
void GifDecoder::StartPrefetching(uint32_t startFrame)
{
    if (this->_pImpl)
    {
        this->_pImpl->StartPrefetching(startFrame);
    }
}

void GifDecoder::StopPrefetching()
{
    if (this->_pImpl)
    {
        this->_pImpl->StopPrefetching();
    }
}

void GifDecoder::SetCurrentFrame(uint32_t currentFrame)
{
    if (this->_pImpl)
    {
        this->_pImpl->_currentPlaybackFrame = currentFrame;
    }
}

void GifDecoder::ResetCanvas()
{
    if (this->_pImpl)
    {
        this->_pImpl->WaitForSlurp();  // the slurp thread sizes _canvas
        std::lock_guard<std::mutex> lock(this->_pImpl->_decodeMutex);

        this->_pImpl->ResetComposition();

        // Clear ALL caches to force complete re-composition from clean canvas
        this->_pImpl->_frameCache.clear();
        this->_pImpl->_cachedFrameIndices.clear();
        this->_pImpl->_bgraPremultipliedCache.clear();
    }
}

Renderer::Backend GifDecoder::GetBackend() const
{
    if (this->_pImpl && this->_pImpl->_deviceContext)
    {
        return this->_pImpl->_deviceContext->GetBackend();
    }
    return Renderer::Backend::DUMMY;
}

void* GifDecoder::GetNativeTexturePtr(int frameIndex)
{
    if (!this->_pImpl)
    {
        return nullptr;
    }
    this->_pImpl->WaitForSlurp();
    if (frameIndex < 0 || static_cast<uint32_t>(frameIndex) >= this->_pImpl->_frameCount)
    {
        return nullptr;
    }

    // Check if we already have this texture cached
    auto it = this->_pImpl->_textureCache.find(frameIndex);
    if (it != this->_pImpl->_textureCache.end() && it->second)
    {
        void* ptr = it->second->GetNativeTexturePtr();
        return ptr;
    }

    // Get the frame pixels to ensure it's cached
    const uint8_t* pixels = this->GetFramePixelsBGRA32Premultiplied(static_cast<uint32_t>(frameIndex));
    if (!pixels)
    {
        return nullptr;
    }

    // Create or retrieve a texture for this frame
    if (!this->_pImpl->_deviceContext)
    {
        return nullptr;
    }

    auto texture = this->_pImpl->_deviceContext->CreateTexture(
        this->_pImpl->_width,
        this->_pImpl->_height,
        pixels,
        this->_pImpl->_width * this->_pImpl->_height * 4);

    if (texture)
    {
        // Cache the texture so it stays alive
        this->_pImpl->_textureCache[frameIndex] = texture;

        // CRITICAL: Update the texture with pixel data to GPU
        // CreateTexture initializes surfaces but doesn't call Update()
        bool updateResult = texture->Update(pixels, this->_pImpl->_width * this->_pImpl->_height * 4);
        if (!updateResult)
        {
            GifBolt::DebugLog("[GetNativeTexturePtr] WARNING: Texture::Update() failed during creation for frame %d\n", frameIndex);
        }

        void* ptr = texture->GetNativeTexturePtr();
        return ptr;
    }

#ifdef _WIN32
    OutputDebugStringA("[GifDecoder] GetNativeTexturePtr: CRITICAL - CreateTexture returned null\n");
#endif
    return nullptr;
}

bool GifDecoder::UpdateGpuTexture(int frameIndex)
{
    if (!this->_pImpl)
    {
        return  false;
    }

    this->_pImpl->WaitForSlurp();
    uint32_t fc = this->_pImpl->_frameCount;

    if (frameIndex < 0 || static_cast<uint32_t>(frameIndex) >= fc)
    {
        return false;
    }

#ifdef _WIN32
    char dbgMsg[256];
    sprintf_s(dbgMsg, sizeof(dbgMsg),
        "[GifDecoder::UpdateGpuTexture] frameIndex=%d\n", frameIndex);
    OutputDebugStringA(dbgMsg);
#endif

    // Get the frame pixels
    const uint8_t* pixels = this->GetFramePixelsBGRA32Premultiplied(static_cast<uint32_t>(frameIndex));
    if (!pixels)
    {
        GifBolt::DebugLog("[UpdateGpuTexture] ERROR: GetFramePixelsBGRA32Premultiplied returned null for frame %d\n", frameIndex);
        return false;
    }

    const bool updated = this->_pImpl->UploadTexture(static_cast<uint32_t>(frameIndex), pixels);
    if (!updated)
    {
        GifBolt::DebugLog("[UpdateGpuTexture] WARNING: texture upload failed for frame %d\n", frameIndex);
    }
    return updated;
}

bool GifDecoder::AdvanceFrameAndUpdateGpuTexture()
{
    if (!this->_pImpl)
    {
        return false;
    }
    this->_pImpl->WaitForSlurp();
    if (this->_pImpl->_frameCount == 0)
    {
        return false;
    }

    // Advance to next frame with automatic wrapping for infinite loops
    uint32_t prevFrame = this->_pImpl->_gpuRenderFrame;
    this->_pImpl->_gpuRenderFrame = (this->_pImpl->_gpuRenderFrame + 1) % this->_pImpl->_frameCount;

    // Update GPU texture for the new frame
    const uint8_t* pixels = this->GetFramePixelsBGRA32Premultiplied(static_cast<uint32_t>(this->_pImpl->_gpuRenderFrame));
    if (!pixels)
    {
        return false;
    }

    return this->_pImpl->UploadTexture(this->_pImpl->_gpuRenderFrame, pixels);
}

void* GifDecoder::GetCurrentGpuTexturePtr() const
{
    if (!this->_pImpl)
    {
        return nullptr;
    }
    this->_pImpl->WaitForSlurp();
    if (this->_pImpl->_frameCount == 0)
    {
        return nullptr;
    }

    auto it = this->_pImpl->_textureCache.find(this->_pImpl->_gpuRenderFrame);
    if (it != this->_pImpl->_textureCache.end() && it->second)
    {
        return it->second->GetNativeTexturePtr();
    }

    return nullptr;
}

bool GifDecoder::UploadGpuPixels(const uint8_t* pixels, size_t byteCount)
{
    if (!this->_pImpl || pixels == nullptr)
    {
        return false;
    }
    Impl& impl = *this->_pImpl;
    const size_t needed = static_cast<size_t>(impl._width) * impl._height * 4;
    if (needed == 0 || byteCount < needed || !impl._deviceContext)
    {
        return false;
    }
    if (!impl._streamTexture)
    {
        impl._streamTexture = impl._deviceContext->CreateTexture(impl._width, impl._height, pixels, needed);
        if (!impl._streamTexture)
        {
            GifBolt::DebugLog("[UploadGpuPixels] ERROR: CreateTexture failed\n");
            return false;
        }
    }
    return impl._streamTexture->Update(pixels, needed);
}

void* GifDecoder::GetGpuStreamTexturePtr() const
{
    if (!this->_pImpl || !this->_pImpl->_streamTexture)
    {
        return nullptr;
    }
    return this->_pImpl->_streamTexture->GetNativeTexturePtr();
}

}  // namespace GifBolt
