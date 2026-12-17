🇪🇸 Español&nbsp;|&nbsp;🇬🇧 [English](README.en.md)

# AppuntaMed — API de Citas Médicas con Arquitectura Limpia en .NET

API REST para gestionar la agenda de una clínica (doctores, pacientes, consultorios y citas) construida con **.NET 10**, **Arquitectura Limpia** y la **seguridad delegada en Keycloak**. Nació de un curso de Arquitectura Limpia, pero no se quedó en el curso: cambié el modelo de identidad y de autorización, adapté el dominio y le sumé infraestructura, pruebas y CI hasta dejarlo funcionando de punta a punta.

[![CI](https://github.com/iliana212/AppuntaMed/actions/workflows/ci.yml/badge.svg)](https://github.com/iliana212/AppuntaMed/actions/workflows/ci.yml) ![.NET](https://img.shields.io/badge/.NET-10-512BD4?logo=dotnet) ![SQL Server](https://img.shields.io/badge/SQL%20Server-2022-CC2927?logo=microsoftsqlserver&logoColor=white) ![Keycloak](https://img.shields.io/badge/Auth-Keycloak-4D4D4D?logo=keycloak&logoColor=white) ![Docker](https://img.shields.io/badge/Docker-Compose-2496ED?logo=docker&logoColor=white) ![Tests](https://img.shields.io/badge/Tests-xUnit%20%2B%20Testcontainers-5E5E5E?logo=xunit)

## En un vistazo

- 6 proyectos de código organizados por **Arquitectura Limpia**: el dominio no depende de nada y todas las dependencias apuntan hacia adentro
- Autenticación con **Keycloak** (OpenID Connect / JWT) y autorización **por permisos** derivados de los roles del realm (`Admin`, `Doctor`, `Patient`), más reglas de **propiedad**: un paciente solo ve y modifica lo suyo
- Agenda de citas con estados y reglas de negocio (sin choques de horario de doctor, consultorio ni paciente, sin citas en el pasado), correo de confirmación y recordatorios diarios
- Catálogo relacionado de profesiones y especialidades (5 profesiones y 19 especialidades): una especialidad siempre pertenece a la profesión del doctor, garantizado también por la base de datos
- Todo el sistema se levanta con un solo comando: `docker compose up -d --build` (API, SQL Server, Keycloak y Mailpit), con datos de demo y usuarios listos para probar
- Más de 400 pruebas, incluidas pruebas de integración contra un SQL Server real, y CI en GitHub Actions

## Arquitectura

Cada flecha significa "depende de":

```mermaid
graph TB
    API["AppuntaMed.API<br/><sub>Controladores · autenticación · manejo de errores · composición</sub>"]
    Persistence["AppuntaMed.Persistence<br/><sub>EF Core · SQL Server · migraciones · seeding</sub>"]
    Security["AppuntaMed.Security<br/><sub>Claims de Keycloak → usuario actual</sub>"]
    Notifications["AppuntaMed.Notifications<br/><sub>Correos de confirmación y recordatorio</sub>"]
    Application["AppuntaMed.Application<br/><sub>Casos de uso · validadores · permisos · interfaces</sub>"]
    Domain["AppuntaMed.Domain<br/><sub>Entidades · objetos de valor · reglas de negocio</sub>"]

    API --> Persistence
    API --> Security
    API --> Notifications
    API --> Application
    Persistence --> Application
    Security --> Application
    Notifications --> Application
    Application --> Domain
```

Y así corre con Docker Compose:

```mermaid
graph LR
    Cliente([Cliente / Scalar])
    API["AppuntaMed.API<br/><sub>localhost:8081</sub>"]
    SQL[("SQL Server 2022")]
    KC["Keycloak<br/><sub>localhost:8080 · realm AppuntaMed</sub>"]
    Mail["Mailpit<br/><sub>localhost:8025</sub>"]

    Cliente -- "POST /api/auth" --> API
    API -- "obtiene el token" --> KC
    Cliente -- "Bearer JWT" --> API
    API -. "valida firma y emisor" .-> KC
    API --- SQL
    API -. "SMTP" .-> Mail
```

El dominio (`Domain`) no conoce ni a EF Core ni a ASP.NET; la capa de aplicación (`Application`) define las interfaces (repositorios, usuario actual, notificaciones) y las implementan Persistence, Security y Notifications. La API solo compone todo.

## Proyectos

| Proyecto | Responsabilidad |
|---|---|
| **AppuntaMed.Domain** | Entidades (`Appointment`, `Doctor`, `Patient`, `ConsultingRoom`, `Profession`, `Speciality`), objetos de valor (`Email`, `PhoneNumber`, `TimeInterval`) y sus invariantes |
| **AppuntaMed.Application** | Un caso de uso por carpeta (comando/consulta, validador y handler), mediador propio, permisos por rol y reglas de propiedad |
| **AppuntaMed.Persistence** | EF Core con SQL Server, repositorios, unidad de trabajo, migraciones, catálogo inicial y *seeding* de datos de demo |
| **AppuntaMed.Security** | Traduce los claims del token de Keycloak al usuario actual (id, roles) |
| **AppuntaMed.Notifications** | Correo de confirmación de cita y recordatorios |
| **AppuntaMed.API** | Controladores, autenticación JWT, políticas de autorización, manejo global de errores, tarea de recordatorios y *health check* |
| **AppuntaMed.Tests** | Pruebas unitarias y de integración |

## Roles y permisos

Los roles viven en Keycloak (realm `AppuntaMed`); la API los convierte en **permisos** y cada endpoint exige uno. Además, en los casos de uso se verifica que el usuario solo toque **sus propios** datos.

| Rol | Qué puede hacer |
|---|---|
| **Admin** | Todo: gestionar doctores, pacientes, consultorios y cualquier cita |
| **Doctor** | Ver y listar sus citas, completarlas, cancelarlas o marcarlas como "no se presentó"; listar pacientes; crear y actualizar su perfil |
| **Patient** | Crear y cancelar **sus** citas, ver y actualizar **su** perfil; consultar doctores y profesiones |

## API

| Recurso | Endpoints |
|---|---|
| **Citas** `/api/appointments` | `GET` (lista por rango de fechas) · `GET /{id}` · `POST` · `POST /{id}/cancel` · `/complete` · `/noshow` |
| **Doctores** `/api/doctors` | `GET` (filtros por nombre, profesión y especialidad; paginado) · `GET /{id}` · `POST` · `PUT /{id}` · `DELETE /{id}` |
| **Pacientes** `/api/patients` | `GET` (paginado) · `GET /{id}` · `POST` · `PUT /{id}` · `DELETE /{id}` |
| **Profesiones** `/api/professions` | `GET` (catálogo con sus especialidades) |
| **Consultorios** `/api/consultingrooms` | CRUD (solo `Admin`) |
| **Auth** `/api/auth` | `POST` login y `POST /refresh` (flujo de contraseña, pensado para desarrollo) |
| **Salud** `/health` | Anónimo; lo usa Docker |

Los errores de la aplicación se devuelven como `application/problem+json` con el código correcto (`400` validación o regla de negocio, `403` propiedad, `404` recurso inexistente); los `401` y `403` por falta de token o de permiso los resuelve la autenticación y la autorización. Las listas de doctores y pacientes aceptan `page` (≥ 1) y `pageSize` (1 a 100) y devuelven el total (con los filtros aplicados) en el header `total-items`.


## Decisiones de arquitectura e ingeniería

- **Arquitectura Limpia con la regla de dependencias aplicada de verdad** — el dominio no referencia ningún otro proyecto; la capa de aplicación depende solo del dominio y expone interfaces que la infraestructura implementa.
- **Dominio rico, no un saco de propiedades** — las entidades validan sus invariantes en el constructor y exponen operaciones con nombre (`CancelAppointment`, `UpdateSpecialization`...) con setters privados; `Email`, `PhoneNumber` y `TimeInterval` son objetos de valor mapeados como `ComplexProperty` de EF Core.
- **Casos de uso con mediador propio y FluentValidation** — cada caso de uso es un comando o consulta con su validador y su handler; los validadores se ejecutan antes del handler y sus errores salen como un `400` con la lista completa.
- **Keycloak en lugar de ASP.NET Identity** — la API no guarda contraseñas ni emite tokens: valida el JWT (firma, emisor y audiencia) y toma los roles del claim del realm.
- **Autorización en dos niveles** — (1) permisos: una política por cada permiso, registradas recorriendo la lista de permisos para que no se pueda olvidar una; (2) propiedad: el caso de uso verifica que un paciente o doctor solo acceda a **sus** recursos, evitando que cambiar un `id` en la URL exponga datos ajenos.
- **Manejo global de errores** — un `IExceptionHandler` traduce las excepciones de dominio y de aplicación a `404`, `403` o `400` en formato `problem+json`; los errores inesperados devuelven un mensaje genérico (`500`) sin filtrar detalles internos.
- **El historial médico no se borra en cascada** — las claves foráneas de las citas son `Restrict` y los casos de uso rechazan borrar un doctor, paciente o consultorio con citas, con un `400` explicativo en vez de una excepción de base de datos.
- **Integridad garantizada por la base de datos, no solo por el código** — la especialidad de un doctor se enlaza con una **llave foránea compuesta** `(ProfessionId, SpecialityId)`: ni siquiera un `UPDATE` manual puede asignar una especialidad de otra profesión (y con especialidad nula la restricción no aplica, para los médicos generales).
- **Datos iniciales con dos mecanismos distintos** — el catálogo de profesiones y especialidades es *reference data* y viaja en las migraciones (`HasData`, con ids fijos); los datos de demo son opcionales (`Seeding:DemoData`) y su *seeder* es idempotente: se puede ejecutar cuantas veces haga falta sin duplicar nada.
- **Ids de demo ligados a Keycloak** — el `UserId` de cada doctor y paciente sembrado es el `sub` de su usuario en el realm, así que al iniciar sesión con `ana` el API la reconoce como la paciente Ana; una prueba verifica que el código y el JSON del realm no se desalineen.
- **Recordatorios resistentes** — una tarea en segundo plano envía cada día a las 8:00 los recordatorios de las citas del día siguiente, en una zona horaria configurable (`Reminders:TimeZoneId`); un error al enviar un correo se registra y no detiene la aplicación.
- **Reservas sin condición de carrera** — "comprobar y luego insertar" no es seguro si dos peticiones llegan a la vez, así que reservar abre una transacción y toma *application locks* de SQL Server (`sp_getapplock`) del doctor, el consultorio y el paciente, siempre en el mismo orden para evitar *deadlocks*; la segunda petición espera y ya ve la cita de la primera. Antes se valida que doctor, paciente y consultorio existan (`404`) y que no haya choques (`400`). Si el candado no se obtiene a tiempo, responde `409`.
- **Correo con patrón outbox** — el correo de confirmación se guarda en la tabla `OutboxMessages` en la **misma transacción** que la cita; una tarea en segundo plano (`Outbox:PollingSeconds`, 10 s por defecto) lo envía y reintenta con *backoff* (1, 2, 4, 8 min; 5 intentos). Un fallo de SMTP ya no devuelve error con la cita creada. Varias instancias de la API pueden ejecutar la tarea a la vez sin duplicar correos: cada mensaje se reclama en su propia transacción con `UPDLOCK, READPAST` (el equivalente de `SKIP LOCKED`), así que una instancia salta lo que otra está enviando. La entrega sigue siendo *at-least-once*: si el proceso muere justo después de enviar y antes de confirmar, el correo se reenvía.
- **Observabilidad con OpenTelemetry** — trazas, métricas y logs (el código sigue usando `ILogger`). Se instrumentan ASP.NET Core, `HttpClient`, SQL Server y el runtime, más spans propios: `appuntamed.appointments.create`, `appuntamed.locks.acquire` (cuánto espera una reserva por sus locks) y `appuntamed.outbox.deliver` (uno por correo). Los tags llevan solo ids y banderas, sin datos personales, y `/health` queda fuera de las trazas y el sondeo del outbox no deja ningún span cuando no hay nada pendiente; cada ejecución real aparece como una sola traza `appuntamed.outbox.run`. No se exporta nada salvo que exista `OTEL_EXPORTER_OTLP_ENDPOINT`. Para verlo: `docker compose -f docker-compose.yml -f docker-compose.observability.yml up -d --build` y abrir http://localhost:18888 (Aspire Dashboard).
- **Visibilidad operativa** — la tarea del outbox registra cada fallo de envío (`Warning`) y cada mensaje que agota sus intentos (`Error`, con id y tipo, sin direcciones ni cuerpos). `GET /health/outbox` responde `Degraded` si hay mensajes muertos o atascados (más de `Outbox:StuckMinutes`, 10 por defecto) sin afectar a `/health`, que sigue indicando solo si la API está viva. Los contadores `appuntamed.outbox.delivered`, `.failed` y `.dead` (`System.Diagnostics.Metrics`, sin paquetes) se ven con `dotnet-counters monitor --counters AppuntaMed -n AppuntaMed.API`.
- **Listado de citas paginado** — `GET /api/appointments` devuelve `{ items, total }` con `page` (1 por defecto) y `pageSize` (10 por defecto, máximo 100), igual que doctores y pacientes. El orden es por inicio y luego por id, así las páginas no repiten ni saltan citas. Los recordatorios usan una consulta interna sin paginar.
- **Concurrencia optimista** — `Appointment` tiene un `RowVersion` (rowversion de SQL Server). Si dos personas cambian la misma cita a la vez (p. ej. el paciente cancela mientras el doctor la completa), solo se guarda un cambio: el otro recibe `409` y puede recargar y reintentar.
- **Idempotency key** — `POST /api/appointments` acepta la cabecera opcional `Idempotency-Key` (hasta 100 caracteres, p. ej. un GUID). Si el cliente reintenta con la misma clave (timeout, doble clic), recibe la cita original en vez de un `400` o una cita duplicada; la misma clave con otra petición responde `422`. El registro se guarda en la misma transacción que la cita y la clave pertenece al usuario autenticado. Una petición que falla no consume la clave. Se conserva 24 h (`Idempotency:RetentionHours`).
- **Limpieza programada** — la misma tarea del outbox borra cada hora (`Outbox:PurgeEveryMinutes`) los mensajes ya enviados con más de 7 días (`Outbox:RetentionDays`) y las claves de idempotencia vencidas. Los mensajes pendientes o fallidos (`LastError`) nunca se borran.
- **`201 Created` con `Location`** — los `POST` que crean recursos devuelven el id en el cuerpo y la URL del recurso en la cabecera `Location`.
- **Fechas siempre en UTC y reloj inyectado** — `TimeInterval` rechaza inicio igual o posterior al fin y normaliza sus fechas a UTC (sin zona = UTC); EF las devuelve con `Kind=Utc`. Handlers, validadores y tareas usan `TimeProvider`, así las pruebas controlan "ahora".
- **Contenerización completa** — `Dockerfile` multi-stage con usuario sin privilegios, SQL Server con *healthcheck*, Keycloak con el realm importado automáticamente, Mailpit para ver los correos, y migraciones y seeding al arrancar. Keycloak está configurado para que el emisor del token (`localhost:8080`) y la ruta interna entre contenedores (`keycloak:8080`) convivan.
- **Pruebas de integración contra un SQL Server real** — `WebApplicationFactory` más Testcontainers ejecutan la API completa con migraciones y seeding reales; solo se sustituyen la autenticación (cabeceras que emiten los mismos claims que Keycloak, así corren las políticas y reglas de propiedad reales) y el correo (se registra en lugar de enviarse). Las pruebas no modifican los datos de demo: crean los suyos en horarios únicos.
- **Pruebas que vigilan la configuración** — comprueban que el puerto de Docker coincide con el cliente de Keycloak, que `.env.example` documenta todas las variables, que la versión de .NET es la misma en proyectos, Dockerfile y pipeline, y que ninguna prueba lee archivos ignorados por git.
- **Integración continua con GitHub Actions** — en cada push y pull request compila, ejecuta las pruebas unitarias y de integración con cobertura, levanta todo el stack con Docker Compose y ejecuta una prueba de humo (login, token aceptado por la API entre contenedores, datos sembrados). CodeQL analiza el código cada semana y en cada pull request, y Dependabot mantiene las dependencias sin saltar a versiones mayores de .NET.
- **Secretos fuera del control de versiones** — contraseñas parametrizadas con `.env` (solo se versiona `.env.example`); las contraseñas del realm son **únicamente de desarrollo**.

## Stack técnico

`.NET 10` · `ASP.NET Core` · `Entity Framework Core` · `SQL Server` · `Keycloak (OpenID Connect / JWT)` · `FluentValidation` · `Scrutor` · `Scalar / OpenAPI` · `xUnit` · `NSubstitute` · `Testcontainers` · `coverlet` · `Docker` / `Docker Compose` · `Mailpit` · `GitHub Actions` · `CodeQL` · `Dependabot`

## Cómo correrlo localmente

Requisitos: Docker.

```bash
git clone https://github.com/iliana212/AppuntaMed.git
cd AppuntaMed

cp .env.example .env   # define MSSQL_SA_PASSWORD (sin ";") y la contraseña del admin de Keycloak

docker compose up -d --build
```

La primera vez se descargan las imágenes y el API tarda un poco en estar listo: aplica las migraciones y carga los datos de demo (doctores, pacientes, consultorios y citas) al arrancar.

| Servicio | URL |
|---|---|
| API + documentación (Scalar) | http://localhost:8081/scalar |
| Keycloak (administración) | http://localhost:8080 |
| Mailpit (correos enviados) | http://localhost:8025 |
| Health check | http://localhost:8081/health |

**Usuarios de demo** (importados desde `keycloak/realm-appuntamed.json`; solo para desarrollo):

| Usuario | Rol | Contraseña |
|---|---|---|
| `admin` | Admin | `Admin123!` |
| `dr.carlos` · `dr.laura` · `dr.miguel` · `dr.patricia` · `dr.jorge` | Doctor | `Doctor123!` |
| `ana` · `beto` · `carmen` · `diego` · `elena` | Patient | `Patient123!` |

**Probarlo:**

```bash
# 1. Iniciar sesión como la paciente Ana y guardar el token
TOKEN=$(curl -s -X POST http://localhost:8081/api/auth \
  -H "Content-Type: application/json" \
  -d '{"user":"ana","psswd":"Patient123!"}' | jq -r .access_token)

# 2. Consultar el catálogo (cualquier rol puede)
curl -H "Authorization: Bearer $TOKEN" http://localhost:8081/api/professions

# 3. Sin token: 401
curl -i http://localhost:8081/api/professions
```

En Scalar (`/scalar`) agrega el header `Authorization: Bearer <token>` a la petición. Para ver la autorización por propiedad, pide con el token de Ana el perfil de otro paciente: la API responde `403`. Si creas una cita como paciente, el correo de confirmación aparece en Mailpit unos segundos después (lo envía la tarea de outbox).

Para comprobar que todo el stack funciona de punta a punta: `bash scripts/smoke-test.sh` (necesita `curl` y `jq`). Para empezar desde cero (base de datos, realm y correos): `docker compose down -v`.

**Depurar desde el IDE:** levanta solo la infraestructura (`docker compose up -d sqlserver keycloak`) y define con `dotnet user-secrets` la cadena de conexión (`ConnectionStrings:AppuntaMedSqlServer`) y la sección `Authentication` (`Authority`, `Audience`, `RequireHttpsMetadata`) del proyecto `AppuntaMed.API`. Aplica las migraciones con `dotnet ef database update --project AppuntaMed.Persistence --startup-project AppuntaMed.API` (con `Seeding:DemoData=true` también carga los datos de demo). Reservar una cita encola un correo: sin la sección `CONFIG_EMAIL` la cita se crea igual, pero el correo falla y se reintenta; para ver los correos conviene el stack completo de Docker con Mailpit.

## Pruebas

```bash
dotnet test                                    # todas (requiere Docker)
dotnet test --filter "Category!=Integration"   # solo unitarias, sin Docker
dotnet test --filter "Category=Integration"    # solo integración
```

| Nivel | Qué cubre |
|---|---|
| **Unitarias** | Entidades y objetos de valor; casos de uso con repositorios simulados (incluidas las reglas de propiedad y los fallos); validadores y sus límites; permisos por rol; manejo de errores HTTP; transformación de claims; zona horaria de los recordatorios; y la consistencia de la configuración (Docker, Keycloak, CI) |
| **Integración** | La API completa sobre SQL Server real (migraciones y seeding reales): casos normales, límites (citas contiguas, rangos de fechas, paginación), fallos (`400`, `401`, `403`, `404`) y propiedad; consultas de EF (solapamiento de citas, filtros y orden); restricciones de la base de datos (sin cascada, llave foránea compuesta, índices únicos); y la idempotencia del seeder |




## Capturas

| Scalar — documentación de la API | Correo de confirmación en Mailpit |
|---|---|
| ![Scalar](docs/screenshots/scalar.png) | ![Mailpit](docs/screenshots/mailpit.png) |

| Realm de Keycloak | Health Check |
|---|---|
| ![Keycloak](docs/screenshots/keycloak.png) | ![HealthCheck](docs/screenshots/health.png) |

