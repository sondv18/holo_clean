# HOLO Clean

Dọn đúng chỗ, xóa đúng thứ. Phần mềm Windows miễn phí, không quảng cáo. Quét và dọn hoàn toàn trên máy; chỉ kết nối mạng để kiểm tra bản mới, tắt được trong Cài đặt.

- **Dọn dẹp rác:** file tạm cũ, cache trình duyệt, báo cáo sự cố, ảnh thu nhỏ, Thùng rác.
- **Phân tích dung lượng:** đi từng thư mục để biết chỗ nào chiếm nhiều, tính theo phần thật sự chiếm trên đĩa. Kết quả được lưu lại để lần sau mở là thấy ngay.
- **Tệp trùng lặp** (so SHA-256), **tệp lớn**, **tệp lâu không dùng**, **thư mục rỗng**.
- **Dọn cho lập trình:** Gradle, npm, Composer, pip, Pub, NuGet, VS Code; `node_modules`, `vendor`, `build` trong dự án cũ.
- **Dữ liệu AI:** Hugging Face, Ollama, Whisper, PyTorch.
- **Gỡ ứng dụng**, **quản lý khởi động**, lịch sử dọn dẹp.
- Báo khi có bản mới, cập nhật ngay trong ứng dụng (bản cài đặt).
- Tiếng Việt / English, sáng / tối, 5 màu chủ đạo.

Yêu cầu: Windows 10/11 64-bit, Microsoft Edge WebView2 Runtime (thường có sẵn).

## Build
Không cần Visual Studio, dùng `csc.exe` có sẵn trong Windows:

```
powershell -ExecutionPolicy Bypass -File build.ps1            # bin\CleanHoloAI.exe
powershell -ExecutionPolicy Bypass -File build.ps1 -Test      # kiểm thử trên máy giả
node scripts/i18n.mjs                                         # kiểm tra đủ bản tiếng Anh
powershell -ExecutionPolicy Bypass -File scripts/package.ps1  # release\: portable.zip, có NSIS thì thêm Setup.exe
```

## Cấu trúc
```
src/Guard.cs     hàng rào an toàn, mọi thao tác xóa đều đi qua
src/Junk.cs      danh mục cache được xóa thẳng
src/Scanner.cs   quét ổ, tìm trùng, đưa vào Thùng rác
src/Index.cs     lưu kết quả quét và mã SHA-256 trên máy
src/Windows.cs   ứng dụng đã cài, chương trình khởi động
src/Move.cs      chuyển dữ liệu ứng dụng sang ổ khác, giữ bản cũ, hoàn tác
src/Update.cs    hỏi và tải bản mới từ GitHub, chỗ duy nhất gọi ra Internet
src/Bridge.cs    cầu nối với giao diện, cài đặt, lịch sử
src/App.cs       cửa sổ + WebView2
web/             giao diện (HTML/CSS/JS thuần), nhúng vào exe
lib/webview2/    WebView2 SDK của Microsoft (giấy phép BSD, xem LICENSE.txt trong đó)
```

## Miễn trừ trách nhiệm, điều khoản bổ sung, bảo mật
Giấy phép GPL-3.0 trở lên. Phần mềm cung cấp nguyên trạng, không bảo hành. Xem `MIEN-TRU-TRACH-NHIEM.md`, `DIEU-KHOAN-BO-SUNG.md`, `SECURITY.md`.
