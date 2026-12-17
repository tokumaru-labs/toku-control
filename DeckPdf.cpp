// The default PdfPage renderer can crash in the display driver at process exit.
// Render a single page on the Windows software rasterizer (WARP) instead.
#define WIN32_LEAN_AND_MEAN
#define NOMINMAX
#include <windows.h>
#include <roapi.h>
#include <d3d11.h>
#include <d2d1_1.h>
#include <windows.data.pdf.interop.h>
#include <winrt/Windows.Foundation.h>
#include <winrt/Windows.Storage.Streams.h>
#include <winrt/Windows.Data.Pdf.h>
#include <algorithm>
#include <cmath>
#include <cstring>

extern "C" HRESULT WINAPI CreateRandomAccessStreamOnFile(PCWSTR, DWORD, REFIID, void**);

namespace
{
    using namespace winrt;
    using namespace winrt::Windows::Data::Pdf;
    using namespace winrt::Windows::Storage::Streams;

    constexpr UINT MaxEdge = 2048;
    constexpr size_t PixelBytes = 4;

    void Render(PdfPage const& page, UINT width, UINT height, BYTE* pixels, size_t capacity)
    {
        // Validate the actual output rectangle independently of the requested edge.
        if (!width || !height || width > MaxEdge || height > MaxEdge)
            throw hresult_invalid_argument();
        const size_t rowBytes = width * PixelBytes;
        if (height > capacity / rowBytes) throw hresult_invalid_argument();
        com_ptr<ID3D11Device> device;
        com_ptr<ID3D11DeviceContext> context;
        check_hresult(D3D11CreateDevice(nullptr, D3D_DRIVER_TYPE_WARP, nullptr,
            D3D11_CREATE_DEVICE_BGRA_SUPPORT, nullptr, 0, D3D11_SDK_VERSION, device.put(), nullptr, context.put()));
        auto dxgi = device.as<IDXGIDevice>();
        com_ptr<IPdfRendererNative> renderer;
        check_hresult(PdfCreateRenderer(dxgi.get(), renderer.put()));

        D3D11_TEXTURE2D_DESC desc{};
        desc.Width = width; desc.Height = height;
        desc.MipLevels = 1; desc.ArraySize = 1;
        desc.Format = DXGI_FORMAT_B8G8R8A8_UNORM;
        desc.SampleDesc.Count = 1;
        desc.BindFlags = D3D11_BIND_RENDER_TARGET | D3D11_BIND_SHADER_RESOURCE;
        com_ptr<ID3D11Texture2D> target;
        check_hresult(device->CreateTexture2D(&desc, nullptr, target.put()));
        auto surface = target.as<IDXGISurface>();
        auto params = PdfRenderParams(sc_PdfRenderParamsDefaultSrcRect, width, height);
        check_hresult(renderer->RenderPageToSurface(page.as<::IUnknown>().get(), surface.get(), POINT{}, &params));

        desc.Usage = D3D11_USAGE_STAGING;
        desc.BindFlags = 0;
        desc.CPUAccessFlags = D3D11_CPU_ACCESS_READ;
        com_ptr<ID3D11Texture2D> staging;
        check_hresult(device->CreateTexture2D(&desc, nullptr, staging.put()));
        context->CopyResource(staging.get(), target.get());
        D3D11_MAPPED_SUBRESOURCE map{};
        check_hresult(context->Map(staging.get(), 0, D3D11_MAP_READ, 0, &map));
        if (!map.pData || map.RowPitch < rowBytes)
        {
            context->Unmap(staging.get(), 0);
            throw hresult_error(E_UNEXPECTED);
        }
        // RowPitch includes GPU padding. Keep both offsets pointer-sized on x64.
        const auto source = static_cast<const BYTE*>(map.pData);
        for (size_t y = 0; y < height; ++y)
            std::memcpy(pixels + y * rowBytes, source + y * map.RowPitch, rowBytes);
        context->Unmap(staging.get(), 0);
    }
}

extern "C" __declspec(dllexport) HRESULT WINAPI RenderDeckPage(
    PCWSTR path, UINT index, UINT edge, BYTE* pixels, UINT bytes, UINT* width, UINT* height, UINT* count) noexcept
{
    if (!path || !pixels || !width || !height || !count) return E_INVALIDARG;
    *width = *height = *count = 0;
    if (!edge || edge > MaxEdge || bytes < PixelBytes * edge * edge)
        return E_INVALIDARG;
    // Called on an MTA worker. Release the page, stream and D3D objects before returning.
    HRESULT init = RoInitialize(RO_INIT_MULTITHREADED);
    if (FAILED(init)) return init;
    HRESULT result = S_OK;
    try
    {
        IRandomAccessStream input{nullptr};
        winrt::check_hresult(CreateRandomAccessStreamOnFile(path, 0, winrt::guid_of<IRandomAccessStream>(), winrt::put_abi(input)));
        auto pdf = PdfDocument::LoadFromStreamAsync(input).get();
        const UINT pageCount = pdf.PageCount();
        if (index >= pageCount) throw winrt::hresult_invalid_argument();
        auto page = pdf.GetPage(index);
        auto size = page.Size();
        if (!std::isfinite(size.Width) || !std::isfinite(size.Height) || size.Width <= 0 || size.Height <= 0)
            throw winrt::hresult_invalid_argument();
        double scale = static_cast<double>(edge) / std::max(size.Width, size.Height);
        const auto w = std::clamp<UINT>(static_cast<UINT>(std::round(size.Width * scale)), 1, edge);
        const auto h = std::clamp<UINT>(static_cast<UINT>(std::round(size.Height * scale)), 1, edge);
        Render(page, w, h, pixels, bytes);
        page.Close();
        input.Close();
        *width = w; *height = h; *count = pageCount;
    }
    catch (...) { result = winrt::to_hresult(); }
    RoUninitialize();
    return result;
}
