// SPDX-License-Identifier: MIT
// SPDX-FileCopyrightText: 2026 GifBolt Contributors

#include "PixelBuffer.h"

#include <cstring>

namespace GifBolt
{

PixelBuffer::PixelBuffer(size_t sizeInBytes)
    : m_Data(sizeInBytes), m_Size(sizeInBytes)
{
}

void PixelBuffer::Resize(size_t sizeInBytes)
{
    if (sizeInBytes > m_Data.size())
    {
        m_Data.resize(sizeInBytes);
    }
    m_Size = sizeInBytes;
}

void PixelBuffer::CopyFrom(const void* source, size_t sizeInBytes)
{
    if (source == nullptr || sizeInBytes == 0)
    {
        m_Size = 0;
        return;
    }

    Resize(sizeInBytes);

    std::memcpy(m_Data.data(), source, sizeInBytes);
}

}  // namespace GifBolt
