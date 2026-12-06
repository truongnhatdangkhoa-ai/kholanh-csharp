# File mẫu thật cho test hồi quy nạp file (1.359)

4 file do người dùng gửi ngày 06/12/2026, ĐÃ ẨN DANH trước khi đưa vào repo:
- Tên khách / chủ hàng / công ty kho / địa chỉ / email / tên người ký → thay bằng «KHACH nn», «mail@example.com», «(đã ẩn)».
- Cắt còn vài chục dòng đầu (+ vài dòng cuối với file .xls); GIỮ nguyên hình dạng: tên sheet, sheet ẩn, dòng tựa + dòng tiêu đề, kiểu ô số / ngày, ô gộp.
- `ke-toan.xlsx`: công thức đã đổi thành giá trị (bản gốc có công thức + liên kết ngoài, đã bỏ liên kết ngoài).
- `ton-gui-kho.xls`: viết lại bằng BIFF8 (cùng cấu trúc), không phải byte-giống file gốc.

Số lượng / trọng lượng giữ nguyên số thật của các dòng được giữ lại. KHÔNG thêm file chưa ẩn danh vào đây (kho mã đang công khai tạm).
Test: `NapFileHoiQuy359Tests`. File mới → ẩn danh theo cùng cách rồi thêm test.
