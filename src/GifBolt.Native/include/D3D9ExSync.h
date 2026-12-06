// SPDX-License-Identifier: MIT
// SPDX-FileCopyrightText: 2026 GifBolt Contributors

#pragma once

#ifdef _WIN32

#include <windows.h>

namespace GifBolt
{
namespace Renderer
{

/// \brief Outcome of a bounded wait on a D3D event query.
enum class WaitResult
{
    Done,     ///< The GPU reached the query: everything issued before it has completed.
    Timeout,  ///< Still running when the time budget ran out.
    Failed    ///< GetData failed (device lost, removed, reset...).
};

/// \brief Waits for an event query, never longer than \p timeoutMs.
///
/// Polls GetData: a short spin, then SwitchToThread, then Sleep(0), so a stalled GPU does not burn
/// a core. A timeout of 0 polls once. Works with any type that has the IDirect3DQuery9::GetData
/// signature (a fake in the tests).
/// \param query The query, already issued with D3DISSUE_END.
/// \param timeoutMs Time budget in milliseconds.
/// \return Done when the query is signaled, Timeout when it is not in time, Failed on a D3D error.
template <typename Query>
WaitResult WaitForEventQuery(Query* query, DWORD timeoutMs)
{
    if (query == nullptr)
    {
        return WaitResult::Failed;
    }
    const ULONGLONG deadline = GetTickCount64() + timeoutMs;
    DWORD data = 0;
    for (unsigned spin = 0;; ++spin)
    {
        // D3DGETDATA_FLUSH (1) only on the first poll: it flushes the command buffer, once is
        // enough.
        const HRESULT hr = query->GetData(&data, sizeof(data), spin == 0 ? 1u : 0u);
        if (hr == S_OK)
        {
            return WaitResult::Done;
        }
        if (FAILED(hr))
        {
            return WaitResult::Failed;
        }
        if (GetTickCount64() >= deadline)
        {
            return WaitResult::Timeout;
        }
        if (spin < 64)
        {
            YieldProcessor();
        }
        else if (spin < 256)
        {
            SwitchToThread();
        }
        else
        {
            Sleep(0);
        }
    }
}

}  // namespace Renderer
}  // namespace GifBolt

#endif  // _WIN32
