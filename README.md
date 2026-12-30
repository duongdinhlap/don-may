# Dọn Máy

Chương trình dọn rác, gỡ chương trình hàng loạt và tăng tốc cho Windows 10/11. Giao diện tiếng Việt, không cần cài đặt.

## [Tải DonMay.zip](https://github.com/duongdinhlap/don-may/raw/main/DonMay.zip)

1. Bấm chuột phải vào file zip, chọn **Extract All**, rồi mở `DonMay.exe`.
2. Nếu Windows báo "Windows protected your PC", bấm **More info**, rồi **Run anyway** (chương trình chưa có chữ ký số).
3. Bấm **Yes** khi Windows hỏi quyền quản trị.

Hãy xem kỹ trước khi gỡ: chương trình đã gỡ phải cài lại mới dùng được.

## Tự biên dịch

Cần .NET SDK 8:

```bash
dotnet build src -c Release -o out
```
