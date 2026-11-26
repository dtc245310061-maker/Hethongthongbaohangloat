# Hệ thống gửi thông báo hàng loạt

Hệ thống tạo chiến dịch thông báo, tạo một delivery job cho mỗi người nhận và xử lý bất đồng bộ qua RabbitMQ. API tiếp nhận yêu cầu; Notification Worker xử lý job và cập nhật kết quả vào PostgreSQL.

## Kiến trúc

```text
Admin Client --> Campaign API --> PostgreSQL
                      |               ^
                      v               |
                  Outbox table        |
                      |               |
                      v               |
                   RabbitMQ --> Notification Workers
```

- `Campaign.Api`: Minimal API quản lý chiến dịch và kết quả.
- `Notification.Worker`: consumer có thể chạy thành nhiều container.
- `Notification.Persistence`: entity và EF Core DbContext dùng PostgreSQL.
- `Notification.Contracts`: message contract dùng chung.
- `Admin.Client`: console client gọi Campaign API.
- PostgreSQL lưu `Campaigns`, `Deliveries` (job gửi) và `OutboxMessages`.
- Transactional outbox giúp không mất job nếu API tạm thời không kết nối được RabbitMQ. Publisher dùng durable queue và publisher confirms.
- Worker dùng manual acknowledgement, idempotent claim trong PostgreSQL và lease cho job đang xử lý. Lỗi gửi được ghi thành `Failed`; gọi API retry để đưa job trở lại outbox.

Trạng thái:

- Campaign: `Draft` -> `Running` -> `Completed`.
- Delivery: `Pending` -> `Processing` -> `Sent` hoặc `Failed`.

## Yêu cầu

- .NET SDK 10.
- Docker Desktop hoặc Docker Engine có Docker Compose.
- Git.

RabbitMQ và PostgreSQL chạy bằng container, không cần cài riêng. `NuGet.Config` dùng nuget.org, không phụ thuộc feed riêng trên máy.

## Chạy toàn bộ hệ thống

Mở PowerShell tại thư mục repository:

```powershell
docker compose up --build --scale notification-worker=3 -d
docker compose ps
```

Khi `campaign-api` healthy, API sẵn sàng tại `http://localhost:8080`. RabbitMQ Management UI tại `http://localhost:15672`.

Mặc định cho demo:

- RabbitMQ user/password: `notifications` / `notifications`.
- PostgreSQL user/password/database: `notifications` / `notifications` / `notifications`.

Có thể ghi đè các giá trị bằng biến môi trường `RABBITMQ_USER`, `RABBITMQ_PASSWORD`, `POSTGRES_USER`, `POSTGRES_PASSWORD`, `POSTGRES_DB`, `API_PORT` và `RABBITMQ_MANAGEMENT_PORT`. Credential mặc định chỉ dành cho demo local.

Mở console client trong terminal:

```powershell
docker compose --profile client run --rm admin-client
```

Xem log của API và các Worker:

```powershell
docker compose logs -f campaign-api notification-worker
```

Dừng hệ thống nhưng giữ lại dữ liệu:

```powershell
docker compose down
```

Chỉ xóa volume khi muốn xóa cả dữ liệu PostgreSQL/RabbitMQ:

```powershell
docker compose down -v
```

## API

`POST /campaigns` tạo campaign và các delivery ở trạng thái `Pending`:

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

Endpoints:

| Method | Path | Mô tả |
|---|---|---|
| `POST` | `/campaigns` | Tạo campaign và delivery jobs |
| `GET` | `/campaigns` | Danh sách campaign; hỗ trợ `skip`, `take` |
| `GET` | `/campaigns/{id}` | Chi tiết và thống kê Pending/Processing/Sent/Failed |
| `POST` | `/campaigns/{id}/start` | Bắt đầu; ghi outbox jobs trong cùng transaction |
| `POST` | `/campaigns/{id}/retry` | Đưa các delivery Failed về Pending và xếp lại |
| `GET` | `/campaigns/{id}/deliveries` | Tra cứu kết quả; hỗ trợ `status`, `skip`, `take` |
| `GET` | `/health` | Health check API và PostgreSQL |

Ví dụ PowerShell:

```powershell
$campaign = Invoke-RestMethod -Method Post -Uri http://localhost:8080/campaigns `
  -ContentType 'application/json' `
  -Body '{"name":"Demo","subject":"Xin chào","body":"Nội dung","recipients":[{"email":"an@example.com","name":"An"}]}'

Invoke-RestMethod -Method Post -Uri "http://localhost:8080/campaigns/$($campaign.id)/start"
Invoke-RestMethod -Uri "http://localhost:8080/campaigns/$($campaign.id)"
```

## Kiểm thử end-to-end

Sau khi chạy Compose với ba Worker, chạy:

```powershell
.\scripts\Test-System.ps1
```

Script kiểm tra health check, tạo campaign, xác minh loại bỏ email trùng, chờ các Worker xử lý, xác minh một job thất bại có thể retry và kiểm tra thống kê cuối cùng.

Worker hiện mô phỏng việc gửi thông báo bằng log, chưa gửi email/SMS thật vì bài toán chưa chọn nhà cung cấp. Địa chỉ kết thúc bằng `.invalid` dùng để demo: lần gửi đầu sẽ thất bại, sau đó có thể gọi endpoint retry để quan sát job được gửi lại thành công.

## Build

```powershell
dotnet restore
dotnet build NotificationSystem.sln
dotnet test NotificationSystem.sln
```

Khi chạy riêng API/Worker, cần có PostgreSQL và RabbitMQ sẵn sàng tại `localhost`; connection string và RabbitMQ settings có thể ghi đè qua environment variables. Khuyến nghị dùng Docker Compose để đảm bảo thứ tự khởi động và service name đồng nhất.
