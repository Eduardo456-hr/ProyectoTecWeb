using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Rendering;
using System.Globalization;
using System.Text.Json;
using System.Text.RegularExpressions;

[Route("api/usuarios")]
[ApiController]
public class UsuariosController : ControllerBase
{
    private readonly HttpClient _httpClient;

    public UsuariosController()
    {
        _httpClient = new();
        _httpClient.BaseAddress = new Uri("https://jsonplaceholder.typicode.com");
    }

    #region 1) Lista de Contactos
    // GET: /api/usuarios
    [HttpGet]
    public async Task<IActionResult> GetUsuarios()
    {
        var users = await GetAllUsers();
        if (users is null) return StatusCode(502, "Error consultando JSONPlaceholder");

        var usuarios = users
            .Select(u => new
            {
                id = u.id,
                nombreCompleto = u.name,
                username = u.username,
                email = u.email,
                ciudad = u.address?.city ?? "",
                empresa = u.company?.name ?? "",
                telefono = TelExt(u.phone)
            })
            .OrderBy(x => x.nombreCompleto, StringComparer.OrdinalIgnoreCase)
            .ToList();

        object? distribucion = null;

        if (usuarios.Count > 5)
        {
            distribucion = usuarios
                .Where(x => !string.IsNullOrWhiteSpace(x.ciudad))
                .GroupBy(x => x.ciudad)
                .OrderBy(g => g.Key, StringComparer.OrdinalIgnoreCase)
                .ToDictionary(g => g.Key, g => g.Count());
        }

        var resultado = new
        {
            totalUsuarios = usuarios.Count,
            distribucionPorCiudad = distribucion,
            usuarios = usuarios
        };

        return Content(JsonHelper.ToJson(resultado), "application/json");
    }
    #endregion

    #region 2A) Búsqueda por ciudad
    // GET: /api/usuarios/ciudad?nombre={texto}
    [HttpGet("ciudad")]
    public async Task<IActionResult> BuscarPorCiudad([FromQuery] string nombre)
    {
        if (string.IsNullOrWhiteSpace(nombre))
            return BadRequest("Debe especificar 'nombre'. Ej: /api/usuarios/ciudad?nombre=gwen");

        var users = await GetAllUsers();
        if (users is null) return StatusCode(502, "Error consultando JSONPlaceholder");

        var needle = nombre.Trim();

        var filtrados = users
            .Where(u => (u.address?.city ?? "").Contains(needle, StringComparison.OrdinalIgnoreCase))
            .Select(u => new
            {
                id = u.id,
                nombre = u.name,
                ciudad = u.address?.city ?? "",
                coordenadas = $"{u.address?.geo?.lat ?? "0"}, {u.address?.geo?.lng ?? "0"}"
            })
            .OrderBy(x => x.nombre, StringComparer.OrdinalIgnoreCase)
            .ToList();

        var resultado = new
        {
            ciudadBuscada = nombre,
            totalEncontrados = filtrados.Count,
            usuarios = filtrados
        };

        return Content(JsonHelper.ToJson(resultado), "application/json");
    }
    #endregion

    #region 2B) Búsqueda por cercanía
    // GET: /api/usuarios/cercanos?lat={lat}&lng={lng}&radio={km}
    [HttpGet("cercanos")]
    public async Task<IActionResult> Cercanos([FromQuery] double lat, [FromQuery] double lng, [FromQuery] double radio)
    {
        if (radio <= 0)
            return BadRequest("radio debe ser mayor a 0");

        var users = await GetAllUsers();
        if (users is null) return StatusCode(502, "Error consultando JSONPlaceholder");

        var cercanos = users
            .Select(u =>
            {
                double latU = ParseDouble(u.address?.geo?.lat);
                double lngU = ParseDouble(u.address?.geo?.lng);

                double dist = Distancia(latU, lngU, lat, lng);

                return new
                {
                    id = u.id,
                    nombre = u.name,
                    ciudad = u.address?.city ?? "",
                    coordenadas = $"{latU.ToString(CultureInfo.InvariantCulture)}, {lngU.ToString(CultureInfo.InvariantCulture)}",
                    distanciaKm = dist,
                    distanciaAproximada = $"{Math.Round(dist)} km",
                    ubicacion = $"https://maps.google.com/?q={latU.ToString(CultureInfo.InvariantCulture)},{lngU.ToString(CultureInfo.InvariantCulture)}"
                };
            })
            .Where(x => x.distanciaKm <= radio)
            .OrderBy(x => x.distanciaKm)
            .ToList();

        var resultado = new
        {
            centroBusqueda = new { lat, lng },
            radioBuscado = $"{radio} km",
            totalEncontrados = cercanos.Count,
            usuarios = cercanos
        };

        return Content(JsonHelper.ToJson(resultado), "application/json");
    }
    #endregion

    #region 3) Tarjeta de presentación profesional
    // GET: /api/usuarios/{id}/tarjeta
    [HttpGet("{id}/tarjeta")]
    public async Task<IActionResult> Tarjeta(int id)
    {
        if (id < 1 || id > 10) // JSONPlaceholder users: 1..10
            return BadRequest("id debe estar entre 1 y 10");

        var user = await GetUserById(id);
        if (user is null) return StatusCode(502, "Error consultando JSONPlaceholder");

        // Si el API devolvió vacío (raro), lo manejamos
        if (user.id == 0) return NotFound("Usuario no encontrado");

        double latU = ParseDouble(user.address?.geo?.lat);
        double lngU = ParseDouble(user.address?.geo?.lng);

        var resultado = new
        {
            tarjeta = new
            {
                encabezado = new
                {
                    nombre = (user.name ?? "").ToUpperInvariant(),
                    usuario = "@" + (user.username ?? "")
                },
                contacto = new
                {
                    email = user.email ?? "",
                    telefono = TelExt(user.phone),
                    sitioWeb = WebHttps(user.website)
                },
                direccion = new
                {
                    completa = $"{user.address?.street ?? ""}, {user.address?.suite ?? ""} - {user.address?.city ?? ""}, {user.address?.zipcode ?? ""}",
                    geo = $"{latU.ToString(CultureInfo.InvariantCulture)}, {lngU.ToString(CultureInfo.InvariantCulture)}"
                },
                empresa = new
                {
                    nombre = user.company?.name ?? "",
                    lema = $"\"{user.company?.catchPhrase ?? ""}\"",
                    giro = user.company?.bs ?? ""
                },
                mapa = $"https://maps.google.com/?q={latU.ToString(CultureInfo.InvariantCulture)},{lngU.ToString(CultureInfo.InvariantCulture)}"
            }
        };

        return Content(JsonHelper.ToJson(resultado), "application/json");
    }
    #endregion

    #region 4) Directorio telefónico inteligente
    // GET: /api/usuarios/telefonos
    [HttpGet("telefonos")]
    public async Task<IActionResult> Telefonos()
    {
        var users = await GetAllUsers();
        if (users is null) return StatusCode(502, "Error consultando JSONPlaceholder");

        var directorio = users.Select(u =>
        {
            bool tieneExt = TieneExt(u.phone);

            return new
            {
                id = u.id,
                nombre = u.name,
                telefonoOriginal = u.phone ?? "",
                telefonoFormateado = TelExt(u.phone),
                tieneExtension = tieneExt,
                email = u.email ?? ""
            };
        }).ToList();

        var resultado = new
        {
            totalContactos = directorio.Count,
            contactosConExtension = directorio.Count(x => x.tieneExtension),
            contactosSinExtension = directorio.Count(x => !x.tieneExtension),
            directorio = directorio
        };

        return Content(JsonHelper.ToJson(resultado), "application/json");
    }
    #endregion

    #region Helpers (estilo de tus amigos)
    private async Task<List<User>?> GetAllUsers()
    {
        var r = await _httpClient.GetAsync("users");
        if (!r.IsSuccessStatusCode) return null;

        var json = await r.Content.ReadAsStringAsync();
        return JsonSerializer.Deserialize<List<User>>(json, Opt()) ?? new List<User>();
    }

    private async Task<User?> GetUserById(int id)
    {
        var r = await _httpClient.GetAsync($"users/{id}");
        if (!r.IsSuccessStatusCode) return null;

        var json = await r.Content.ReadAsStringAsync();
        return JsonSerializer.Deserialize<User>(json, Opt());
    }

    private JsonSerializerOptions Opt() => new() { PropertyNameCaseInsensitive = true };

    private bool TieneExt(string? phone)
        => !string.IsNullOrWhiteSpace(phone) && phone.IndexOf('x', StringComparison.OrdinalIgnoreCase) >= 0;

    // Reemplazo robusto: 
    //"x123", " x123", " x 123" (may/min) -> " ext. 123"
    private string TelExt(string? phone)
    {
        if (string.IsNullOrWhiteSpace(phone)) return "";
        return Regex.Replace(phone, @"\s*x\s*(\d+)", " ext. $1", RegexOptions.IgnoreCase);
    }

    private string WebHttps(string? website)
    {
        if (string.IsNullOrWhiteSpace(website)) return "";
        website = website.Trim();

        if (website.StartsWith("https://", StringComparison.OrdinalIgnoreCase)) return website;
        if (website.StartsWith("http://", StringComparison.OrdinalIgnoreCase))
            return "https://" + website.Substring(7);

        return "https://" + website;
    }

    // fórmula exacta de la consigna
    private double Distancia(double latU, double lngU, double lat, double lng)
    {
        return Math.Sqrt(Math.Pow(latU - lat, 2) + Math.Pow(lngU - lng, 2)) * 100;
    }

    private double ParseDouble(string? s)
    {
        if (string.IsNullOrWhiteSpace(s)) return 0;
        return double.TryParse(s, NumberStyles.Any, CultureInfo.InvariantCulture, out var v) ? v : 0;
    }
    #endregion

    #region Modelo API (igual que tus amigos, dentro del controller)
    public class User
    {
        public int id { get; set; }
        public string? name { get; set; }
        public string? username { get; set; }
        public string? email { get; set; }
        public string? phone { get; set; }
        public string? website { get; set; }
        public Address? address { get; set; }
        public Company? company { get; set; }
    }

    public class Address
    {
        public string? street { get; set; }
        public string? suite { get; set; }
        public string? city { get; set; }
        public string? zipcode { get; set; }
        public Geo? geo { get; set; }
    }

    public class Geo
    {
        public string? lat { get; set; }
        public string? lng { get; set; }
    }

    public class Company
    {
        public string? name { get; set; }
        public string? catchPhrase { get; set; }
        public string? bs { get; set; }
    }
    #endregion
}