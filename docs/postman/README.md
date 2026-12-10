# Postman API Testing – Notification System

Bộ Postman này kiểm thử các endpoint đang có của Campaign API; không tạo endpoint mới và không giả lập response. Kịch bản retry dùng recipient `retry-check@example.invalid`, domain được `SimulatedNotificationSender` dùng để làm thất bại lần gửi đầu. Worker hiện có thể gửi thành công ở lần retry kế tiếp. Bộ test không khẳng định đã kiểm thử ba lần thất bại.

## Yêu cầu

- Postman Desktop hoặc Postman Web: cài từ [postman.com/downloads](https://www.postman.com/downloads/).
- Docker Desktop đang chạy.
- Docker Compose v2 (`docker compose`).

## Khởi động hệ thống

Từ thư mục gốc repository, chạy:

```powershell
docker compose up -d --build
```

Compose mặc định publish Campaign API tại `http://localhost:8080`; health check của container gọi `/health`. API khởi tạo schema PostgreSQL khi khởi động và cần PostgreSQL cùng RabbitMQ hoạt động. Chờ các container ở trạng thái chạy/healthy, sau đó có thể xác nhận API bằng:

```powershell
Invoke-RestMethod http://localhost:8080/health
```

Nếu chạy API trực tiếp bằng profile `http` trong Visual Studio/dotnet, launch profile hiện dùng `http://localhost:5030`; khi đó sửa `baseUrl` trong Environment sang `http://localhost:5030`. Không ghi connection string hoặc mật khẩu vào Collection/Environment.

## Import vào Postman

1. Chọn **Import** trong Postman.
2. Import `Notification-System.postman_collection.json`.
3. Import `Notification-System.postman_environment.json`.
4. Chọn Environment **Notification System - Local** ở góc trên bên phải.
5. Đảm bảo `baseUrl` trỏ tới địa chỉ API đang chạy. `campaignId`, `deliveryId`, `failureCampaignId` và `failureDeliveryId` để trống trước lần chạy đầu; script sẽ cập nhật chúng.

## Chạy từng request

Mở collection **Notification System** và chạy request theo thứ tự trong từng nhóm:

1. **01 - Health Check**: kiểm tra `/health`.
2. **02 - Campaign Management**: tạo campaign, lấy danh sách/chi tiết và cập nhật khi còn Draft.
3. **03 - Campaign Execution**: bắt đầu campaign thường và xem trạng thái cùng thống kê.
4. **04 - Delivery Management**: xem deliveries, lọc Failed và xem lịch sử attempts.
5. **05 - Retry Management**: tạo campaign `.invalid` riêng, start, kiểm tra delivery Failed cùng attempts, retry rồi kiểm tra trạng thái thực tế từ API.
6. **06 - Negative Testing**: kiểm tra dữ liệu sai, GUID, trạng thái nghiệp vụ và HTTP method không được hỗ trợ.

Các request phụ thuộc vào ID được lưu tự động sau request tạo campaign hoặc lấy delivery. Chạy riêng một request phụ thuộc cần chạy các request tạo ID trước. Kịch bản retry cần worker đang chạy; sau khi start, để worker xử lý trước khi chạy **Get Failed Delivery For Retry**. Nếu delivery chưa kịp chuyển sang Failed thì test tương ứng sẽ báo lỗi thay vì giả định kết quả. Khi chạy Runner, đặt **Request delay** khoảng 2000 ms để worker có thời gian nhận và xử lý message giữa các request. Nếu môi trường khởi động chậm, chạy lại request kiểm tra trạng thái sau khi worker hoàn tất.

## Chạy toàn bộ Collection

1. Mở collection, chọn **Run** / **Run collection**.
2. Chọn Environment **Notification System - Local**.
3. Để thứ tự request mặc định; không bỏ chọn các request tạo campaign hoặc start.
4. Đặt **Request delay** khoảng `2000 ms` để giảm khả năng truy vấn trạng thái trước khi worker xử lý xong.
5. Chọn **Run Notification System**.

Collection Runner tiếp tục chạy negative tests sau luồng retry. Vì vậy, nếu API/worker chưa sẵn sàng hoặc delivery lỗi chưa được xử lý kịp, các kiểm tra phụ thuộc sẽ hiện Failed trung thực.

## Đọc kết quả

- Runner hiển thị số **Passed** và **Failed** theo từng request/toàn collection.
- Mở từng request và tab **Test Results** để xem assertion nào thành công hoặc thất bại.
- Trong luồng retry, response của `Get Failed Delivery For Retry` phải chứa delivery thực tế có `status: "Failed"` và `attemptCount: 1`; lịch sử phải ghi attempt 1 thất bại. Response của retry phải là `202`. `Get Deliveries After Retry` xác nhận trạng thái thực tế sau xử lý (theo sender hiện tại dự kiến `Sent`, attempt count `2`).
- HTTP status `400`, `404`, `405` hoặc `409` trong negative test là response dự kiến; test chỉ Passed nếu nhận đúng status và nội dung lỗi được API trả về tương ứng.
- API trả `Pending`, `Processing`, `Sent`, `Failed` dưới dạng chuỗi. Thống kê campaign gồm `pendingCount`, `processingCount`, `sentCount`, `failedCount`.
- Retry chỉ nhận delivery Failed còn attempts; giới hạn trong mã là **3 attempts tổng cộng**. Sender mô phỏng chỉ gây lỗi ở attempt đầu với domain `.invalid`, sau đó có thể thành công. Vì vậy kịch bản này xác nhận lỗi thật và retry thật, nhưng không chứng minh được ba lần gửi thất bại.

## Ảnh minh chứng nên chụp

1. Collection đã import và Environment đang chọn, với `baseUrl` hiển thị.
2. `GET /health` trả `200` và test Passed.
3. `POST /campaigns` trả `201`; Environment có `campaignId` được tự động lưu.
4. Campaign detail trước/sau start với các số Pending/Sent/Failed thực tế.
5. Retry: delivery Failed, attempt history có lỗi lần đầu, response `202`, và delivery sau retry.
6. Collection Runner Summary thể hiện tổng Passed/Failed sau khi chạy.

Không chụp hoặc chia sẻ connection string, mật khẩu hay thông tin nhạy cảm khác trong ảnh.

## Endpoints được gọi

`GET /health`; `POST /campaigns`; `GET /campaigns?skip=0&take=50`; `GET /campaigns/{id}`; `PUT /campaigns/{id}`; `POST /campaigns/{id}/start`; `GET /campaigns/{id}/deliveries?skip=0&take=50`; `GET /campaigns/{id}/deliveries?status=Failed&skip=0&take=50`; `GET /campaigns/{id}/deliveries/{deliveryId}/attempts`; `POST /campaigns/{id}/retry`. Các đường dẫn negative testing chỉ kiểm tra lỗi trên route/hành vi đã triển khai.
