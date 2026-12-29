# OpenTaan

[English](README.md) | **Tiếng Việt**

[![game-server](https://github.com/ILPAL/opentaan-server/actions/workflows/game-server.yml/badge.svg)](https://github.com/ILPAL/opentaan-server/actions/workflows/game-server.yml)
[![admin-server](https://github.com/ILPAL/opentaan-server/actions/workflows/admin-server.yml/badge.svg)](https://github.com/ILPAL/opentaan-server/actions/workflows/admin-server.yml)
[![stack](https://github.com/ILPAL/opentaan-server/actions/workflows/stack.yml/badge.svg)](https://github.com/ILPAL/opentaan-server/actions/workflows/stack.yml)
[![security](https://github.com/ILPAL/opentaan-server/actions/workflows/security.yml/badge.svg)](https://github.com/ILPAL/opentaan-server/actions/workflows/security.yml)

Máy chủ mở cho phần mềm khách (client) của trò chơi trực tuyến TAAN: một máy chủ
trò chơi viết bằng .NET, giao tiếp bằng giao thức TCP nhị phân của phần mềm khách,
và một hệ thống quản trị (back office) viết bằng Spring Boot, giúp người vận hành
quản lý tài khoản và nền kinh tế trong trò chơi.

> Hãy đọc [thông báo pháp lý](#thông-báo-pháp-lý) trước khi sử dụng hoặc vận hành
> mã nguồn này. Bạn phải tuân thủ pháp luật về sở hữu trí tuệ và quyền tác giả của
> nước Cộng hòa Xã hội Chủ nghĩa Việt Nam, và tự chịu trách nhiệm về những gì mình
> sử dụng.

Bản tiếng Anh ([README.md](README.md)) là bản tham chiếu cho nội dung kỹ thuật.
Thông báo pháp lý có cùng ý nghĩa ở cả hai ngôn ngữ. README của từng dịch vụ và các
tài liệu trong `docs/` được viết bằng tiếng Anh.

Hai vấn đề định hình thiết kế:

- **Giao thức không có đặc tả.** Có 343 loại gói tin, và một byte sai không sinh ra
  lỗi: phần mềm khách bị treo hoặc thoát. Vì vậy, tính đúng đắn được định nghĩa là
  *khớp từng byte* với các phiên tham chiếu ghi lại từ phần mềm khách, chứ không
  phải bằng việc đọc mã. Dữ liệu tham chiếu đó được rút ra từ chính các tệp của
  phần mềm khách, nên được cung cấp cục bộ thay vì đưa vào kho mã.
- **Hệ thống quản trị làm dịch chuyển giá trị.** Các điều chỉnh kinh tế thay đổi
  tài sản của người chơi. Hệ thống được xây dựng với những biện pháp kiểm soát mà
  một ngân hàng đòi hỏi: hợp đồng API được viết trước mã, kiểm tra quyền ở mọi
  endpoint, phê duyệt bốn mắt (four-eyes) và khóa idempotency cho mọi điều chỉnh
  vàng, cùng một nhật ký kiểm toán chỉ ghi thêm, liên kết bằng chuỗi băm, ghi lại
  mọi thao tác của người vận hành.

## Kiến trúc

```mermaid
flowchart LR
    client["Game client"] -- "TCP :2180<br/>encrypted binary protocol" --> game["game-server<br/>.NET 10"]
    operator["Operator<br/>browser or CLI"] -- "OpenID Connect sign-in" --> keycloak["Keycloak"]
    operator -- "REST :8080<br/>bearer token" --> admin["admin-server<br/>Spring Boot 4 · Java 25"]
    admin -. "token signing keys" .-> keycloak
    admin --> db[("PostgreSQL 18")]
    flyway["Flyway"] -- "applies database/migrations" --> db
    game --> db
    admin -. "control channel (planned)<br/>kick, mute" .-> game
```

| Đường dẫn | Nội dung |
|---|---|
| [`game-server/`](game-server) | Giải pháp .NET 10: tầng truyền tải, bộ mã hóa gói tin, máy chủ trò chơi cùng phần lưu trữ PostgreSQL, và các bài kiểm thử |
| [`admin-server/`](admin-server) | Hệ thống quản trị Spring Boot 4, sinh ra từ hợp đồng OpenAPI |
| [`contracts/`](contracts) | Những gì mọi bản cài đặt cùng tuân theo, bắt đầu từ API quản trị |
| [`database/`](database) | Các migration Flyway; nơi duy nhất định nghĩa bảng |
| [`deploy/`](deploy) | Realm Keycloak và script thêm người vận hành |
| [`secrets/`](secrets) | Các tệp bí mật cục bộ, gắn vào dưới dạng Docker secret; không bao giờ đưa vào kho mã |
| [`client-data/`](client-data) | Các tệp cục bộ tùy chọn của phần mềm khách, gắn vào container của máy chủ trò chơi |
| [`docker-compose.yml`](docker-compose.yml) | Toàn bộ hệ thống trên một máy |

## Chạy thử

Cài Docker, tạo hai tệp bí mật cục bộ, khởi động hệ thống và thêm chính bạn làm
người vận hành.

```sh
openssl rand -base64 32 | tr -d '\n' > secrets/db_password
openssl rand -base64 32 | tr -d '\n' > secrets/keycloak_admin_password
docker compose up --build -d
deploy/keycloak/add-operator.sh your-name admin
```

Sau đó đăng nhập và gọi API:

```sh
TOKEN=$(curl -s http://localhost:8081/realms/opentaan/protocol/openid-connect/token \
  -d grant_type=password -d client_id=opentaan-cli -d username=your-name \
  --data-urlencode "password=<your password>" | jq -r .access_token)

curl -H "Authorization: Bearer $TOKEN" http://localhost:8080/api/accounts/1
```

| URL | Có gì ở đó |
|---|---|
| http://localhost:8080/swagger-ui.html | Hợp đồng API quản trị, có thể duyệt xem |
| http://localhost:8080/actuator/health | Tình trạng của máy chủ quản trị |
| http://localhost:8081 | Keycloak (người dùng `admin`, mật khẩu trong `secrets/keycloak_admin_password`) |
| `localhost:2180` | Máy chủ trò chơi (TCP) |

Phần mềm dòng lệnh (`opentaan-cli`) dùng password grant và chỉ dành cho phát triển
cục bộ; phần mềm trên trình duyệt dùng authorization code với PKCE.

## Cách kiểm tra tính đúng đắn

| Kiểm tra | Ở đâu | Phát hiện được gì |
|---|---|---|
| Đóng khung ở tầng truyền tải | `game-server/tests/OpenTaan.Transport.Tests` | Độ dài vượt quá mức phần mềm khách có thể nhận, khung bị cắt cụt hoặc bị tách đôi, phần thân không được checksum bao phủ, seed được tăng mà thiếu hiệu chỉnh reserved-zero |
| Phiên tham chiếu | `game-server/tests/OpenTaan.Conformance.Tests` | Bản sao dữ liệu tham chiếu bị hỏng hoặc thiếu: mã gói tin không xác định, gói tin kích thước cố định có độ dài sai, registry id không phải checksum của tên, khung bị tầng truyền tải làm thay đổi |
| API viết hợp đồng trước | bản build `admin-server` | Mã lệch khỏi `contracts/openapi/admin-api.yaml`: các controller cài đặt những interface được sinh ra |
| Kiểm thử phân quyền | `AccountsControllerTest`, `AuditControllerTest`, `OperatorRolesTest` | Các nhánh 401 và 403, ánh xạ từ vai trò sang quyền, bí mật lộ ra trong phản hồi |
| Quy tắc kiến trúc | ArchUnit, NetArchTest | Endpoint không kiểm tra quyền, controller gọi thẳng repository, mã tầng truyền tải phụ thuộc vào mã trò chơi |
| Cơ sở dữ liệu thật | Testcontainers | Ánh xạ không khớp với schema mà các migration tạo ra; một lần thử lại chạy đua với yêu cầu ban đầu |
| Ràng buộc cơ sở dữ liệu | `database/migrations` | Đường đi trong mã cho phép người vận hành tự phê duyệt điều chỉnh của chính mình, số tiền bằng 0, từ chối mà không nêu lý do, trả thưởng cho trận đấu mà người chơi đã bỏ cuộc hoặc rời đi |
| Nhật ký kiểm toán | `AuditTrailIT`, `AuditChainTest` | Một mục nhật ký bị sửa hoặc xóa, kể cả khi trigger của cơ sở dữ liệu bị tắt; các tiến trình ghi đồng thời làm rẽ nhánh chuỗi; trình kiểm tra Java và cơ sở dữ liệu không thống nhất về một giá trị băm |
| Toàn bộ hệ thống | `.github/workflows/stack.yml` | Việc kết nối các thành phần, ở mọi pull request: người vận hành đăng nhập qua Keycloak, đọc một tài khoản, đưa một điều chỉnh lớn qua phê duyệt bốn mắt vào outbox, và một kiểm toán viên kiểm tra dấu vết mà các thao tác đó để lại |
| Quét bảo mật | `.github/workflows/security.yml`, `.github/dependabot.yml` | Lỗ hổng mức HIGH hoặc CRITICAL đã có bản sửa trong một trong hai image, ở mọi thay đổi và hằng tuần; cấu hình Dockerfile sai ở mức HIGH hoặc CRITICAL; dependency, base image và action đã lỗi thời. SBOM của mỗi image được lưu cùng bản build |

## Phát triển

| | Build và kiểm thử | Cần có |
|---|---|---|
| Máy chủ trò chơi | `cd game-server && dotnet test --solution OpenTaan.GameServer.slnx` | .NET SDK 10.0.201+ |
| Máy chủ trò chơi, chạy riêng | `cd game-server && dotnet run --project src/OpenTaan.GameServer` (Development: mỗi lần đăng nhập đều tạo tài khoản mà nó ghi tên) | .NET SDK 10.0.201+, PostgreSQL 18 và Flyway. Xem phần [Run](game-server/README.md#run) để cài đặt. |
| Máy chủ quản trị | `cd admin-server && ./mvnw verify` | JDK 25 (kiểm thử tích hợp cần thêm Docker) |

Mỗi dịch vụ có README riêng với đầy đủ chi tiết.

## Các quyết định chính

Mỗi quyết định được trình bày cùng các phương án thay thế và hệ quả trong
[`docs/adr`](docs/adr). Những gì hệ thống bảo vệ, và những gì còn bỏ ngỏ, nằm trong
[mô hình mối đe dọa](docs/security/threat-model.md); cách kiểm tra từng thuộc tính,
cùng những gì các kiểm tra đó đã phát hiện, nằm trong
[How correctness is checked](docs/correctness.md).

- **Cố ý dùng hai nền tảng.** Máy chủ trò chơi cần kiểm soát chi tiết từng byte và
  từng luồng, nên dùng .NET. Hệ thống quản trị là nơi các quy ước doanh nghiệp quan
  trọng nhất, nên dùng Spring Boot. Hai bên chia sẻ hợp đồng, không chia sẻ mã.
- **Schema không thuộc về dịch vụ nào.** Cả hai dùng chung một cơ sở dữ liệu, nên
  Flyway sở hữu các bảng, và mỗi dịch vụ chỉ kiểm tra rằng ánh xạ của mình khớp.
- **Vai trò nằm ở nhà cung cấp định danh; quyền nằm trong mã.** Keycloak cho biết
  người vận hành là ai và giữ những vai trò nào; vai trò nào cấp quyền nào là một
  thay đổi được xem xét trong `application.yml`.
- **Bí mật là các tệp.** Mọi mật khẩu là một Docker secret đọc từ `secrets/`, nên
  không mật khẩu nào được ghi trong tệp compose, đóng gói vào image hay hiện ra trong
  `docker inspect`.

## Trạng thái

| Hạng mục | Trạng thái |
|---|---|
| Máy chủ trò chơi: host, listener, kiểm thử kiến trúc | Xong |
| Máy chủ trò chơi: đóng khung ở tầng truyền tải, mã hóa gói tin và lịch seed | Xong |
| Giao thức trò chơi: phiên tham chiếu, cung cấp cục bộ, không đưa vào kho mã | Đang làm |
| Máy chủ trò chơi: phát lại các phiên tham chiếu qua tầng truyền tải | Xong |
| Máy chủ trò chơi: codec gói tin đến màn hình kết quả, đối chiếu với các phiên | Xong |
| Máy chủ trò chơi: tài khoản, nhân vật, trận đấu và phần thưởng trong PostgreSQL | Xong |
| Máy chủ trò chơi: thẻ kết quả trả vàng hoặc kinh nghiệm khi được chọn | Xong |
| Máy chủ trò chơi: chỉ số bảng điểm, phần thưởng đội dựa trên lối chơi, và huy chương | Xong |
| Máy chủ trò chơi: hành trang, cửa hàng, và di chuyển, mặc, vứt bỏ và sử dụng vật phẩm | Xong |
| Máy chủ trò chơi: mua thẻ bingo, điền ô và nhận thưởng khi hoàn thành | Xong |
| Máy chủ trò chơi: thuộc tính của nhẫn, vòng tay và dây chuyền, kèm phần thưởng chúng cộng thêm sau trận đấu và phòng Super | Xong |
| Máy chủ trò chơi: phần thưởng khi mặc đủ bộ quần áo, vật phẩm chỉ được mặc đúng bộ phận của nó, và thứ tự lượt chơi theo thời gian mỗi lượt đã dùng | Xong |
| Máy chủ trò chơi: guild với các cấp bậc, lời mời, thông báo, trò chuyện và điểm từ những trận đấu của thành viên | Xong |
| Máy chủ trò chơi: bảng xếp hạng nhân vật cập nhật lúc 3 giờ sáng mỗi ngày hoặc mỗi giờ, có phân trang, tìm kiếm và xem thông tin từng nhân vật | Xong |
| Máy chủ trò chơi: nhiệm vụ thất bại khi một màn hết lượt chơi, theo tệp nhiệm vụ của phần mềm khách nếu máy chủ có | Xong |
| Máy chủ trò chơi: đọc các bảng của phần mềm khách từ tệp gốc, XML hoặc JSON, kèm lệnh nhận diện và chuyển đổi chúng | Xong |
| Máy chủ trò chơi: quà tặng giữa các nhân vật | Dự kiến |
| Máy chủ quản trị: tra cứu tài khoản, API viết hợp đồng trước, mô hình phân quyền | Xong |
| Máy chủ quản trị: điều chỉnh kinh tế với phê duyệt bốn mắt và khóa idempotency | Xong |
| Máy chủ quản trị: nhật ký kiểm toán chỉ ghi thêm, liên kết bằng chuỗi băm | Xong |
| Chuyển các điều chỉnh đã được duyệt đến máy chủ trò chơi | Dự kiến: cần trạng thái trò chơi trong máy chủ trò chơi |
| Hệ thống cục bộ với Keycloak, kiểm thử đầu cuối trong CI | Xong |

Toàn bộ kế hoạch, những gì đã xong và những gì sắp tới: [docs/roadmap.md](docs/roadmap.md).

## Thông báo pháp lý

OpenTaan được cấp phép theo [Giấy phép Công cộng GNU, phiên bản 3.0](LICENSE)
(GPLv3). Thông báo này không bổ sung điều khoản nào vào giấy phép đó: thông báo chỉ
nêu rõ ai chịu trách nhiệm về những gì được làm với mã nguồn. Thông báo có cùng ý
nghĩa với [bản tiếng Anh](README.md#legal-notice).

- **Bạn tự chịu trách nhiệm về việc sử dụng.** Mọi cá nhân, tổ chức sử dụng, sửa
  đổi, vận hành hoặc phân phối mã nguồn này tự chịu hoàn toàn trách nhiệm về việc
  tuân thủ mọi quy định pháp luật áp dụng đối với mình, bao gồm pháp luật về quyền
  tác giả và các quyền sở hữu trí tuệ khác, về nhãn hiệu, và các quy định về cung
  cấp dịch vụ trực tuyến. Việc vận hành một máy chủ cho người khác chơi có thể cần
  sự cho phép của chủ sở hữu quyền đối với trò chơi, và ở một số quốc gia, cần giấy
  phép cung cấp dịch vụ trò chơi điện tử trên mạng.
- **Tại Việt Nam,** điều này có nghĩa là pháp luật nước Cộng hòa Xã hội Chủ nghĩa
  Việt Nam, trong đó có:
  - Luật Sở hữu trí tuệ số 50/2005/QH11, được sửa đổi, bổ sung các năm 2009, 2019,
    2022 và gần nhất bởi Luật số 131/2025/QH15, có hiệu lực từ ngày 01/04/2026;
  - Nghị định số 147/2024/NĐ-CP quy định về quản lý, cung cấp, sử dụng dịch vụ
    Internet và thông tin trên mạng, trong đó có dịch vụ trò chơi điện tử trên
    mạng, cùng các nghị định sửa đổi, bổ sung hoặc thay thế nghị định này.

  Người sử dụng phải tự chịu trách nhiệm trước pháp luật về những gì mình sử dụng
  và cách mình sử dụng.
- **Không có tệp của phần mềm khách.** Kho mã này không chứa tệp nào của phần mềm
  khách: không có tệp thực thi, tài nguyên hay tệp dữ liệu, dù ở dạng gốc hay đã
  chuyển đổi (xem [ADR 0010](docs/adr/0010-no-game-client-files.md)). Để chạy máy
  chủ trò chơi với phần mềm khách, bạn cần có bản sao hợp pháp của riêng mình.
  Không phân phối lại phần mềm khách hay bất kỳ tệp nào của nó.
- **Không liên kết.** OpenTaan là một dự án độc lập. Dự án không liên kết với, không
  được xác nhận hay tài trợ bởi nhà phát hành trò chơi hoặc bất kỳ chủ sở hữu quyền
  nào khác. "TAAN" cùng các tên gọi và nhãn hiệu liên quan thuộc về chủ sở hữu của
  chúng, và ở đây chỉ được dùng để cho biết máy chủ hoạt động với phần mềm khách
  nào.
- **Không bảo đảm.** Mã nguồn được cung cấp "nguyên trạng" (as is), không kèm bất kỳ
  bảo đảm nào, và các tác giả không chịu trách nhiệm về bất kỳ thiệt hại hay khiếu
  nại nào phát sinh từ việc sử dụng mã nguồn, như Điều 15 và 16 của giấy phép đã
  nêu.
- **Không phải tư vấn pháp lý.** Nội dung trên không phải là tư vấn pháp lý. Nếu bạn
  không chắc việc mình định làm có hợp pháp hay không, hãy hỏi ý kiến luật sư.
- **Chủ sở hữu quyền.** Nếu bạn là chủ sở hữu quyền đối với trò chơi và có lo ngại
  về kho mã này, vui lòng mở một issue.
