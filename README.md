# Thermalright Lunéa

App Windows điều khiển màn LCD 320x240 trên tản nhiệt Thermalright, thay cho TRCC. Dễ dùng, nhẹ, chạy đều 24 hình/giây.

![Chỉnh chữ và số trên màn hình](docs/chu-va-so.png)

- **Hình nền:** bấm để đổi, kéo thả ảnh, GIF hoặc video vào là xong.
- **Chữ và số:** giờ, ngày, nhiệt độ, tải, xung, điện của CPU và hai GPU, RAM. Kéo thả vị trí, đổi màu, cỡ, font.
- **Chơi game:** hình nền tự đứng yên để máy nhẹ hơn.

![Chọn hình nền](docs/hinh-nen.png)

## Cách chạy

Cần Windows 10/11 64-bit, màn LCD USB `0416:5302`. Tắt TRCC trước khi mở app.

Tự build bằng .NET SDK 8 và .NET Framework 4.7.2 Developer Pack:

```
dotnet build -c Release
```

Dự án cá nhân, không phải sản phẩm của Thermalright. Giấy phép thư viện đi kèm: [lib/licenses.txt](lib/licenses.txt).
