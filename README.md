# 🔍 Driver Checker & PC Manager v4.1 Pro

<p align="center">
  <img src="logo.png" width="160" alt="Driver Checker Logo"/>
  <br>
  <b>Bộ công cụ Cập nhật & Nạp Driver hợp nhất (1-Click .CAB & Windows Update), Quản lý Driver Store (.ZIP), Driver Máy in LAN, Chẩn đoán Phần cứng (BSOD/SMART/Pin) & Cài phần mềm thiết yếu cho Kỹ thuật viên</b>
</p>

<p align="center">
  <img src="https://img.shields.io/badge/Windows-10%20%7C%2011-blue?logo=windows" alt="Windows"/>
  <img src="https://img.shields.io/badge/.NET%20Framework-4.8%20(Built--in)-green" alt=".NET"/>
  <img src="https://img.shields.io/badge/Size-416%20KB%20(Single%20EXE)-orange" alt="Size"/>
  <img src="https://img.shields.io/badge/License-MIT-lightgrey" alt="License"/>
</p>

---

## 🌟 Giới thiệu

**Driver Checker & PC Manager v4.1 Pro** là phần mềm tiện ích gọn nhẹ (~416 KB), chuyên dụng cho kỹ thuật viên và người dùng cá nhân:
- ❌ **Không cần cài phần mềm bên thứ 3** dễ dính adware/màn hình xanh (BSOD).
- 🔒 **100% Driver chính chủ Microsoft (WHQL)** & Bộ lọc Catalog x64 thông minh (loại bỏ nhầm lẫn ARM64/Server).
- 🛡️ **An toàn tuyệt đối:** Tự động tạo Restore Point trước khi nạp driver.
- ⚡ **Chẩn đoán & Cứu hộ:** Phân tích Dump màn hình xanh (BSOD), kiểm tra SMART ổ cứng, đo độ chai pin laptop và Sửa lỗi mạng 1-Click.
- 📄 **Biên bản bàn giao kỹ thuật:** Xuất báo cáo HTML chuyên nghiệp gửi khách hàng.
- 🚀 **Chạy ngay không cần cài đặt**, không phụ thuộc runtime bên ngoài (Windows 10/11 có sẵn .NET Framework 4.8).

---

## 🚀 Tính năng chính

### 1. 🔍 Cập nhật & Nạp Driver hợp nhất (Online & Catalog .CAB)
- Hợp nhất **Quét bản cập nhật Windows Update** và **Nạp Driver thiếu (HWID / Mã 28 / Mã 22)** vào 1 màn hình duy nhất với 4 bộ lọc nhanh: **Tất cả**, **Thiếu Driver**, **Có bản mới**, **Bị tắt (Mã 22)**.
- Đối chiếu phiên bản hiện tại vs bản mới kèm dung lượng gói cài đặt.
- Hiển thị **tốc độ tải thực tế (`KB/s`, `MB/s`)**, **dung lượng đã tải / tổng dung lượng**, phần trăm và thanh tiến trình khi tải gói `.CAB`, Windows Update hoặc bộ Chipset Intel/AMD.

### 2. 🛡️ Tự động tạo System Restore Point
- Tự động tạo điểm khôi phục hệ thống trước khi cài đặt bất kỳ driver nào, phòng ngừa lỗi không tương thích có thể rollback lại ngay.

### 3. 💾 Sao lưu & Khôi phục Driver (Offline)
- **Sao lưu:** Trích xuất toàn bộ driver OEM của máy ra USB qua `pnputil.exe`.
- **Khôi phục:** Cài đặt lại toàn bộ driver từ bản backup trong 1-2 phút, hữu ích nhất khi máy vừa cài Win chưa nhận card mạng / Wi-Fi.

### 4. ⚡ Hỗ trợ Command-line (CLI) cho Kỹ thuật viên
Tích hợp sẵn vào file `.bat` hoặc kịch bản cài Win tự động:
```cmd
DriverChecker.exe /backup "D:\DriverBackup"
DriverChecker.exe /restore "D:\DriverBackup"
```

---

## 📦 Hướng dẫn sử dụng

### Quy trình chuẩn khi cài lại Win:

1. **Trước khi cài Win:**
   - Mở tab **Sao Lưu & Khôi Phục Driver** -> Bấm **Bắt Đầu Sao Lưu** ra USB (hoặc click đúp file `Release/1-Click-SaoLuu-Driver.bat`).
2. **Sau khi cài Win:**
   - **Cách 1 (Không có mạng):** Chạy `Release/1-Click-KhoiPhuc-Driver.bat` bằng quyền Administrator để nhận lại toàn bộ driver gốc.
   - **Cách 2 (Có mạng):** Mở `DriverChecker.exe` để quét và cập nhật các driver mới nhất từ Microsoft.

---

## 🛠️ Biên dịch mã nguồn (Build)

Bạn không cần cài Visual Studio! Windows 10/11 có sẵn trình biên dịch `csc.exe`.

Chỉ cần click đúp file:
```cmd
build.bat
```
Hoặc chạy lệnh Command Prompt:
```cmd
C:\Windows\Microsoft.NET\Framework64\v4.0.30319\csc.exe /target:winexe /out:DriverChecker.exe /platform:anycpu /codepage:65001 /win32manifest:DriverChecker.exe.manifest /win32icon:app.ico /r:System.Management.dll /r:System.Windows.Forms.dll /r:System.Drawing.dll /r:System.ServiceProcess.dll /r:System.IO.Compression.dll /r:System.IO.Compression.FileSystem.dll /r:System.Xml.dll /r:Microsoft.CSharp.dll /r:System.Core.dll /r:System.dll DriverChecker.cs
```

---

## 📄 License
Phát hành theo giấy phép [MIT License](LICENSE). Hoàn toàn miễn phí cho mục đích cá nhân và thương mại.
