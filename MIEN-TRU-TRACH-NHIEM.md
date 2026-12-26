# Miễn trừ trách nhiệm — HOLO Clean

Văn bản này áp dụng cho **mọi người** tải về, cài đặt, sử dụng, sao chép, sửa đổi hoặc phân phối lại HOLO Clean (phần mềm phân tích dung lượng và dọn dẹp file trên máy tính Windows, sau đây gọi là "Phần mềm"). Cài đặt hoặc sử dụng Phần mềm nghĩa là bạn đồng ý với các điều dưới đây. Nếu không đồng ý, xin đừng cài đặt và sử dụng.

Phần mềm phát hành theo giấy phép GNU GPL phiên bản 3 hoặc mới hơn (file `LICENSE`). Văn bản này nhắc lại, làm rõ Điều 15 và 16 của giấy phép đó, và là điều khoản bổ sung theo Điều 7 (xem `DIEU-KHOAN-BO-SUNG.md`). Không có gì ở đây giới hạn các quyền mà GPL-3 trao cho bạn.

## 1. Cung cấp nguyên trạng, không bảo hành

Phần mềm được cung cấp **"nguyên trạng" (as is)**, không có bất kỳ bảo hành nào, dù rõ ràng hay ngụ ý, bao gồm nhưng không giới hạn: bảo đảm không có lỗi, chạy liên tục, phù hợp với một mục đích cụ thể, số liệu chính xác, an toàn tuyệt đối trước tấn công. Toàn bộ rủi ro về chất lượng và hiệu năng của Phần mềm thuộc về người sử dụng.

## 2. Giới hạn trách nhiệm

Trong phạm vi tối đa pháp luật cho phép, tác giả và những người đóng góp **không chịu trách nhiệm** về bất kỳ thiệt hại trực tiếp, gián tiếp, ngẫu nhiên hay hệ quả nào phát sinh từ việc sử dụng hoặc không thể sử dụng Phần mềm, bao gồm: mất hoặc hỏng dữ liệu; mất doanh thu, lợi nhuận; gián đoạn kinh doanh; lộ lọt dữ liệu; bị truy cập trái phép; tranh chấp với khách hàng, nhân viên hay cơ quan nhà nước — kể cả khi đã được báo trước về khả năng xảy ra thiệt hại đó.

## 3. Bản sửa đổi và bản do bên khác phân phối

- Tác giả chỉ phát hành Phần mềm tại kho mã chính thức: https://github.com/sondv18/holo_clean (và các bản cài đặt đính kèm trong mục Releases của kho mã đó).
- Bất kỳ ai cũng có quyền sửa đổi và phân phối lại Phần mềm theo GPL-3. Khi đó, **người sửa đổi, đóng gói lại hoặc phân phối hoàn toàn chịu trách nhiệm** về bản của mình và với người nhận bản đó.
- Tác giả **không chịu trách nhiệm** về bất kỳ bản nào đã bị sửa đổi, biên dịch lại, đóng gói lại hoặc tải từ nguồn khác ngoài kho mã chính thức, bao gồm: lỗ hổng bảo mật, mã độc, cửa hậu, việc gỡ bỏ hay làm yếu cơ chế bảo mật (danh sách thư mục được bảo vệ, bước đưa vào Thùng rác, bước kiểm tra lại trước khi xóa…), thu thập dữ liệu trái phép, hay mọi thiệt hại do các thay đổi đó gây ra.
- Bản sửa đổi không được mang tên, thương hiệu của Phần mềm và phải ghi rõ là bản sửa đổi (`DIEU-KHOAN-BO-SUNG.md`). Nếu bạn nhận được một bản mang tên HOLO Clean từ nguồn không chính thức, hãy coi đó là bản không do tác giả phát hành.

## 4. Trách nhiệm của người sử dụng

Người sử dụng Phần mềm tự chịu trách nhiệm:

- **Sao lưu dữ liệu quan trọng** ở nơi khác trước khi dọn, và thử khôi phục để chắc bản sao lưu dùng được.
- Xem kỹ danh sách file, thư mục trước khi bấm dọn hoặc đưa vào Thùng rác.
- Kiểm tra Thùng rác trước khi đổ, vì đổ xong thì không khôi phục được.
- Có quyền hợp pháp đối với máy tính và dữ liệu mà mình dọn; trên máy của cơ quan thì theo quy định của cơ quan.
- Chỉ tải Phần mềm từ kho mã chính thức và cập nhật bản mới nhất.

## 5. Lưu ý riêng của HOLO Clean

- **Đây là phần mềm xóa file.** Các mục rác và cache bị **xóa thẳng**, không qua Thùng rác. File do bạn tự chọn (file lớn, cũ, trùng, thư mục tự sinh của dự án) được đưa vào Thùng rác của Windows; nếu Thùng rác không chứa nổi, Windows sẽ hỏi có xóa hẳn không.
- Phần mềm có nhiều lớp kiểm tra để tránh xóa nhầm, nhưng **không thể biết file nào quan trọng với bạn**. Nhãn "cũ", "trùng", "tự sinh" chỉ là gợi ý.
- Xóa cache của công cụ lập trình hoặc model AI thì phải tải lại, có thể mất nhiều thời gian và dung lượng mạng.
- File trong thư mục OneDrive bị xóa cũng sẽ mất trên các thiết bị khác cùng tài khoản.
- Dung lượng giải phóng là ước tính, có thể khác thực tế do liên kết cứng, nén và cách tính của ổ đĩa.

## 6. Dịch vụ của bên thứ ba

Phần mềm có thể mở công cụ của Windows và trình gỡ cài đặt của ứng dụng khác. Tác giả không kiểm soát và không chịu trách nhiệm về các công cụ, trình gỡ cài đặt đó hay kết quả của chúng.

## 7. Không phải tư vấn chuyên môn

Phần mềm và tài liệu đi kèm không phải là tư vấn pháp lý, thuế, kế toán hay an ninh mạng. Khi cần, hãy hỏi người có chuyên môn.

## 8. Hiệu lực từng phần

Nếu một phần của văn bản này không có hiệu lực theo pháp luật nơi bạn sử dụng, các phần còn lại vẫn có hiệu lực; phần không có hiệu lực được hiểu theo nghĩa gần nhất với ý định ban đầu mà pháp luật cho phép.

---

## English summary

HOLO Clean is free software licensed under the GNU GPL v3 or later. It is provided **"as is", without warranty of any kind**. To the maximum extent permitted by law, the authors and contributors are not liable for any damages arising from its use, including data loss, business interruption, data breaches or unauthorized access. The authors are responsible only for releases published at https://github.com/sondv18/holo_clean. **Anyone who modifies, repackages or redistributes the software is solely responsible for their version**, including any security vulnerabilities, malware or weakened security they introduce. This software deletes files: junk and caches are deleted permanently, files you select go to the Recycle Bin. Users are responsible for backups and for reviewing every list before cleaning. See `DIEU-KHOAN-BO-SUNG.md` for the additional terms under GPLv3 section 7.
