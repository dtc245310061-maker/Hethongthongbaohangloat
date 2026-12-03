# Hệ thống gửi thông báo hàng loạt

Hệ thống quản lý chiến dịch, tạo delivery cho từng người nhận và xử lý gửi bất đồng bộ qua RabbitMQ. Kết quả được lưu trong PostgreSQL.

## Thành phần

| Project | Vai trò |
|---|---|
| `Admin.Web` | Website quản trị ASP.NET Core MVC, gọi API bằng `IHttpClientFactory` |
| `Admin.Client` | Console client gọi Campaign API |
| `Campaign.Api` | Quản lý chiến dịch, delivery và outbox |
| `Notification.Worker` | Xử lý delivery; có thể chạy nhiều worker |
| `Notification.Contracts` | Message contract dùng chung |
| `Notification.Persistence` | Entity, PostgreSQL và EF Core migrations |

```text
Admin.Web / Admin.Client -> Campaign API -> PostgreSQL
                                  |
                            Outbox -> RabbitMQ -> Workers
```

Campaign chỉ sửa được khi ở trạng thái `Draft`. Mỗi delivery có tối đa 3 lần gửi; lịch sử được lưu trong `DeliveryAttempts`. Worker xử lý bất đồng bộ và chống xử lý trùng dựa trên trạng thái trong database.

API tự áp dụng EF Core migrations khi khởi động. Với database cũ, API kiểm tra schema trước khi ghi baseline migration; schema không đầy đủ sẽ làm ứng dụng dừng mà không xóa dữ liệu.

## Chạy bằng Docker Compose

Yêu cầu: .NET SDK 10 và Docker Compose.

```powershell
docker compose up --build --scale notification-worker=3 -d
docker compose ps
```

### Địa chỉ truy cập

- [Website quản trị](http://localhost:8081)
- [Campaign API](http://localhost:8080)
- [Swagger UI](http://localhost:8080/swagger/)
- [OpenAPI JSON](http://localhost:8080/openapi/v1.json)
- [RabbitMQ Management](http://localhost:15672)

Trong Compose, Admin.Web gọi API qua `http://campaign-api:8080`. Khi chạy website trực tiếp trên máy, mặc định dùng `http://localhost:8080`.

### Cấu hình

Các giá trị mặc định dưới đây chỉ dành cho demo local:

- RabbitMQ: `notifications` / `notifications`
- PostgreSQL: database, user và password đều là `notifications`

Có thể ghi đè bằng biến môi trường:

`RABBITMQ_USER`, `RABBITMQ_PASSWORD`, `POSTGRES_USER`, `POSTGRES_PASSWORD`, `POSTGRES_DB`, `API_PORT`, `ADMIN_WEB_PORT`, `RABBITMQ_MANAGEMENT_PORT`.

Không lưu credential thật trong source code. Khi dừng hệ thống, dùng `docker compose down`; lệnh này giữ dữ liệu trong các volume.

## Chạy riêng Admin.Web

Khởi động Campaign API trước, sau đó chạy từ thư mục repository:

```powershell
$env:CampaignApi__BaseUrl = "http://localhost:8080"
dotnet run --project .\src\Admin.Web\Admin.Web.csproj
```

Mở URL được in trong terminal (thường là `http://localhost:5132`). Browser chỉ giao tiếp với Admin.Web; website gọi Campaign API ở phía server.

Trong biểu mẫu, nhập mỗi người nhận trên một dòng: `email | tên`. Tên là tùy chọn.

## Campaign API

`POST /campaigns` nhận JSON:

```json
{
  "name": "Thông báo lịch bảo trì",
  "subject": "Lịch bảo trì hệ thống",
  "body": "Hệ thống sẽ bảo trì lúc 22:00.",
  "recipients": [
    { "email": "an@example.com", "name": "An" },
    { "email": "binh@example.com", "name": "Bình" }
  ]
}
```

| Method | Endpoint | Chức năng |
|---|---|---|
| `GET` | `/campaigns?skip=0&take=50` | Danh sách và thống kê chiến dịch |
| `POST` | `/campaigns` | Tạo chiến dịch và delivery |
| `GET` | `/campaigns/{id}` | Chi tiết, thống kê trạng thái |
| `PUT` | `/campaigns/{id}` | Cập nhật nội dung/người nhận; chỉ Draft |
| `POST` | `/campaigns/{id}/start` | Bắt đầu gửi |
| `POST` | `/campaigns/{id}/retry` | Retry delivery Failed còn lượt |
| `GET` | `/campaigns/{id}/deliveries?status=Failed` | Kết quả người nhận; hỗ trợ `status`, `skip`, `take` |
| `GET` | `/campaigns/{id}/deliveries/{deliveryId}/attempts` | Lịch sử các lần gửi |
| `GET` | `/health` | Health check API và PostgreSQL |

Email trùng trong cùng chiến dịch được gộp không phân biệt hoa thường. API không retry delivery đã gửi thành công hoặc đã hết 3 lần thử.

### Ví dụ PowerShell

```powershell
$body = @{
  name = "Demo"
  subject = "Xin chào"
  body = "Nội dung thông báo"
  recipients = @(@{ email = "an@example.com"; name = "An" })
} | ConvertTo-Json -Depth 5

$campaign = Invoke-RestMethod -Method Post `
  -Uri "http://localhost:8080/campaigns" `
  -ContentType "application/json" -Body $body

Invoke-RestMethod -Method Post `
  -Uri "http://localhost:8080/campaigns/$($campaign.id)/start"
Invoke-RestMethod -Uri "http://localhost:8080/campaigns/$($campaign.id)"
```

## Build và kiểm thử

```powershell
dotnet restore
dotnet build NotificationSystem.sln
dotnet test NotificationSystem.sln
```

Kiểm thử end-to-end với Worker đang chạy:

```powershell
.\scripts\Test-System.ps1 -MinimumWorkers 2
```

Script tạo chiến dịch kiểm thử, xác nhận gửi qua worker, retry và lịch sử attempts. Địa chỉ `.invalid` được sender mô phỏng dùng để tạo một lần gửi thất bại có thể retry.

## Giới hạn hiện tại

Worker đang dùng `SimulatedNotificationSender`, chưa gửi email/SMS thật. Muốn gửi thật cần chọn nhà cung cấp và cấu hình credential riêng qua secret hoặc biến môi trường; dự án không chứa credential giả. Exactly-once ở nhà cung cấp bên ngoài cũng không được bảo đảm nếu worker dừng sau khi provider nhận tin nhưng trước khi lưu kết quả.
