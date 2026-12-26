# Bảo mật HOLO Clean

## Báo lỗ hổng
Báo riêng qua GitHub Security Advisories của kho mã chính thức (tab Security, Report a vulnerability). Xin đừng mở issue công khai trước khi có bản sửa. Lỗi làm **xóa nhầm file** cũng được xử lý như lỗ hổng bảo mật.

## Cơ chế đang có trong mã nguồn
- **Không mở cổng mạng. Chỉ gọi ra Internet để hỏi và tải bản mới** (`src/Update.cs`): mỗi ngày nhiều nhất một lần khi mở ứng dụng, tới trang phát hành của kho mã này trên GitHub. Không gửi tên tệp, kết quả quét hay thông tin máy; GitHub thấy địa chỉ IP như khi mở trang web. Tắt được trong Cài đặt.
- **Cập nhật do người dùng bấm.** Bộ cài phải đúng tên, đúng địa chỉ của kho mã và khớp SHA-256 do GitHub công bố, kiểm tra lần nữa ngay trước khi mở. SHA-256 không thay được chữ ký số: ai chiếm được tài khoản GitHub của kho mã thì vẫn phát hành được bản giả.
- **Giao diện không ra mạng.** Giao diện nằm sẵn trong exe, WebView2 chỉ được nạp tài nguyên do exe trả lời, có CSP, chặn điều hướng và cửa sổ mới (`src/App.cs`).
- **Chạy bằng quyền người dùng thường**, không xin quyền quản trị, nên không sửa được Windows hay Program Files.
- **Giao diện không quyết định được đường dẫn nào bị xóa.** Nó chỉ gửi mã mục; lõi tự tra và kiểm tra lại (`src/Bridge.cs`, `src/Scanner.cs`).
- **Vùng cấm** (`src/Guard.cs`): Windows, Program Files, ProgramData, AppData, thư mục ứng dụng đã cài, thư mục gốc của người dùng, dữ liệu Zalo, cơ sở dữ liệu, ổ đĩa ảo, thư mục bạn loại trừ.
- **Không đi qua junction / symlink** khi đo và khi xóa.
- **Kiểm tra lại ngay trước khi xóa:** file đổi dung lượng hoặc ngày sửa từ lúc quét thì bỏ qua. File trùng luôn giữ ít nhất một bản còn nguyên.
- **Di chuyển dữ liệu không xóa bản gốc:** chép, đối chiếu, rồi mới đổi biến môi trường của người dùng hoặc vị trí thư mục Windows. Bản cũ chỉ bị xóa khi bạn bấm và xác nhận, và chỉ khi nó chưa đổi. Bộ quy tắc nằm trong mã, không đọc lệnh từ file ngoài.
- **Kết quả lưu từ lần trước chỉ để xem:** lõi từ chối xóa cho tới khi quét lại xong. File `scan.bin` và `hashes.bin` trong `%LOCALAPPDATA%\CleanHoloAI` có tên thư mục, tên file từ 1 MB và mã SHA-256; không gửi đi đâu, tắt hoặc xóa được trong Cài đặt.
- **File bạn chọn vào Thùng rác**; chỉ danh mục cache cố định (`src/Junk.cs`) mới bị xóa thẳng.
- Không nhúng khóa, mật khẩu hay tài khoản nào trong mã nguồn.

## Nếu bạn sửa và phát hành lại
Phải đổi tên, ghi rõ là bản sửa đổi (`DIEU-KHOAN-BO-SUNG.md`) và tự chịu trách nhiệm về bản đó. Đổi `Updater.Repo` trong `src/Update.cs` sang kho mã của bạn, nếu không bản của bạn sẽ mời người dùng cài bản gốc. Sửa `Guard.cs`, `Junk.cs` hoặc `Scanner.cs` thì phải chạy đủ `build.ps1 -Test`.
