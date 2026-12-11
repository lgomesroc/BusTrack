using AutoMapper;
using BusTrack.BusTrack.API.DTOAPI;
using BusTrack.BusTrack.API.InterfacesAPI.IServicesAPI;
using BusTrack.BusTrack.DB.Classes;
using BusTrack.BusTrack.DB.InterfacesDB.IRepositoriesDB;
using Microsoft.AspNetCore.Http;
using MongoDB.Bson;
using System.Security.Claims;

namespace BusTrack.BusTrack.API.ServicesAPI
{
    public class TripServiceAPI : ITripServiceAPI
    {
        private const string Scheduled = "Agendada";
        private const string InProgress = "Em andamento";
        private const string Completed = "Concluída";
        private const string Cancelled = "Cancelada";

        private readonly ITripRepositoryDB _tripRepository;
        private readonly ITripPassengerRepositoryDB _tripPassengerRepository;
        private readonly IBusRepositoryDB _busRepository;
        private readonly IDriverRepositoryDB _driverRepository;
        private readonly IRouteRepositoryDB _routeRepository;
        private readonly IPassengerRepositoryDB _passengerRepository;
        private readonly IMapper _mapper;
        private readonly ITripAuditRepositoryDB? _auditRepository;
        private readonly IHttpContextAccessor? _httpContextAccessor;
        private readonly IMaintenanceRepositoryDB? _maintenanceRepository;

        public TripServiceAPI(
            ITripRepositoryDB tripRepository,
            ITripPassengerRepositoryDB tripPassengerRepository,
            IBusRepositoryDB busRepository,
            IDriverRepositoryDB driverRepository,
            IRouteRepositoryDB routeRepository,
            IPassengerRepositoryDB passengerRepository,
            IMapper mapper,
            IMaintenanceRepositoryDB? maintenanceRepository = null)
        {
            _tripRepository = tripRepository;
            _tripPassengerRepository = tripPassengerRepository;
            _busRepository = busRepository;
            _driverRepository = driverRepository;
            _routeRepository = routeRepository;
            _passengerRepository = passengerRepository;
            _mapper = mapper;
            _maintenanceRepository = maintenanceRepository;
        }

        public TripServiceAPI(ITripRepositoryDB tripRepository, ITripPassengerRepositoryDB tripPassengerRepository, IBusRepositoryDB busRepository, IDriverRepositoryDB driverRepository, IRouteRepositoryDB routeRepository, IPassengerRepositoryDB passengerRepository, IMapper mapper, ITripAuditRepositoryDB auditRepository, IHttpContextAccessor httpContextAccessor)
            : this(tripRepository, tripPassengerRepository, busRepository, driverRepository, routeRepository, passengerRepository, mapper)
        {
            _auditRepository = auditRepository;
            _httpContextAccessor = httpContextAccessor;
        }

        public async Task<IEnumerable<TripDTOAPI>> GetAllTripsAsync()
        {
            var trips = await _tripRepository.GetAllTripsAsync();

            foreach (var trip in trips)
                SynchronizePlannedDuration(trip);

            return _mapper.Map<IEnumerable<TripDTOAPI>>(trips);
        }

        public async Task<TripDTOAPI?> GetTripByIdAsync(string? id)
        {
            if (string.IsNullOrWhiteSpace(id))
                return null;

            var trip = await _tripRepository.GetTripByIdAsync(id);

            if (trip == null)
                return null;

            SynchronizePlannedDuration(trip);

            return _mapper.Map<TripDTOAPI>(trip);
        }

        public async Task<IEnumerable<TripDetailsDTOAPI>> GetAllTripDetailsAsync()
        {
            var trips = await _tripRepository.GetAllTripsAsync();
            var result = new List<TripDetailsDTOAPI>();

            foreach (var trip in trips)
            {
                SynchronizePlannedDuration(trip);
                result.Add(await BuildTripDetailsAsync(trip));
            }

            return result;
        }

        public async Task<TripDetailsDTOAPI?> GetTripDetailsByIdAsync(string? id)
        {
            if (string.IsNullOrWhiteSpace(id))
                return null;

            var trip = await _tripRepository.GetTripByIdAsync(id);

            if (trip == null)
                return null;

            SynchronizePlannedDuration(trip);

            return await BuildTripDetailsAsync(trip);
        }

        public async Task<TripDTOAPI> CreateTripAsync(TripDTOAPI trip)
        {
            if (trip.DepartureTime <= DateTime.UtcNow)
                throw new ArgumentException(
                    "A saída deve ser agendada para um horário futuro.");

            var plannedDuration = trip.PlannedDuration;

            ValidatePlannedDuration(plannedDuration);

            trip.PlannedDuration = plannedDuration;

            await EnsureNoMaintenanceConflictAsync(
                trip.BusId,
                trip.DepartureTime,
                plannedDuration);

            await ValidateResourceAvailabilityAsync(
                trip.BusId,
                trip.DriverId,
                trip.DepartureTime,
                plannedDuration,
                null);

            var tripDB = _mapper.Map<TripDB>(trip);

            tripDB.Status = Scheduled;
            tripDB.StartedAt = null;
            tripDB.ArrivalTime = null;
            tripDB.Duration = 0;
            tripDB.PlannedDuration = plannedDuration;
            tripDB.LimitPassengers = 0;
            tripDB.Passengers = new List<string>();

            var createdTrip = await _tripRepository.AddTripAsync(tripDB);

            await RecordAuditAsync(createdTrip, "Created", "Criação da viagem", null, createdTrip);

            SynchronizePlannedDuration(createdTrip);

            return _mapper.Map<TripDTOAPI>(createdTrip);
        }

        public async Task<TripDTOAPI?> UpdateTripAsync(
            string? id,
            TripDTOAPI trip)
        {
            if (string.IsNullOrWhiteSpace(id))
                return null;

            var existingTrip = await _tripRepository.GetTripByIdAsync(id);
            if (existingTrip == null) return null;
            var before = existingTrip.ToBsonDocument();

            if (existingTrip == null)
                return null;

            SynchronizePlannedDuration(existingTrip);

            var currentStatus = NormalizeStatus(existingTrip.Status);
            var requestedStatus = NormalizeStatus(trip.Status);

            if (currentStatus == Completed || currentStatus == Cancelled)
                throw new ArgumentException(
                    "Viagens concluídas ou canceladas não podem ser alteradas.");

            if (!IsAllowedTransition(currentStatus, requestedStatus))
                throw new ArgumentException(
                    $"Transição de '{currentStatus}' para '{requestedStatus}' não permitida.");

            if (requestedStatus == Scheduled || requestedStatus == InProgress)
            {
                var busId = trip.BusId ?? existingTrip.BusId;
                var driverId = trip.DriverId ?? existingTrip.DriverId;

                var departure = trip.DepartureTime == default
                    ? existingTrip.DepartureTime
                    : trip.DepartureTime;

                var requestedDuration = trip.PlannedDuration;

                var plannedDuration = requestedDuration > 0
                    ? requestedDuration
                    : GetPlannedDuration(existingTrip);

                ValidatePlannedDuration(plannedDuration);

                await EnsureNoMaintenanceConflictAsync(
                    busId,
                    departure,
                    plannedDuration);

                await ValidateResourceAvailabilityAsync(
                    busId,
                    driverId,
                    departure,
                    plannedDuration,
                    id);

                existingTrip.BusId = busId;
                existingTrip.DriverId = driverId;
                existingTrip.DepartureTime = departure;
                existingTrip.PlannedDuration = plannedDuration;
            }

            if (requestedStatus == InProgress)
            {
                if (DateTime.UtcNow < existingTrip.DepartureTime)
                    throw new ArgumentException(
                        "A viagem só pode entrar em andamento no horário previsto de saída ou depois dele.");

                var now = DateTime.UtcNow;

                existingTrip.Status = InProgress;
                existingTrip.StartedAt = new DateTime(
                    now.Year,
                    now.Month,
                    now.Day,
                    now.Hour,
                    now.Minute,
                    0,
                    DateTimeKind.Utc);

                existingTrip.ArrivalTime = null;
                existingTrip.Duration = 0;
                existingTrip.LimitPassengers = 0;
            }
            else if (requestedStatus == Cancelled)
            {
                existingTrip.Status = Cancelled;
                existingTrip.ArrivalTime = null;
                existingTrip.Duration = 0;
                existingTrip.LimitPassengers = 0;
                existingTrip.Passengers = new List<string>();
            }
            else if (requestedStatus == Completed)
            {
                var startedAt = existingTrip.StartedAt;

                if (currentStatus == Scheduled)
                {
                    if (DateTime.UtcNow < existingTrip.DepartureTime)
                        throw new ArgumentException(
                            "A viagem não pode ser concluída antes do horário previsto de saída.");

                    startedAt = existingTrip.DepartureTime;
                }
                if (startedAt == null) throw new ArgumentException("Registre o início da viagem antes de concluí-la.");
                if (trip.ArrivalTime == null || trip.ArrivalTime == default) throw new ArgumentException("Informe a data e o horário reais de chegada para concluir a viagem.");
                if (trip.ArrivalTime.Value > DateTime.UtcNow) throw new ArgumentException("A chegada real não pode estar no futuro.");
                if (trip.ArrivalTime.Value < startedAt.Value) throw new ArgumentException("A chegada não pode ser anterior ao início da viagem.");
                if (trip.LimitPassengers <= 0) throw new ArgumentException("Informe a quantidade de passageiros transportados para concluir a viagem.");
                var calculatedDuration = (int)Math.Floor((trip.ArrivalTime.Value - startedAt.Value).TotalMinutes);
                if (calculatedDuration <= 0) throw new ArgumentException("A duração da viagem concluída deve ser maior que zero minuto.");
                if (trip.Duration != calculatedDuration) throw new ArgumentException($"A duração informada deve corresponder ao tempo real da viagem: {calculatedDuration} minuto(s).");

                if (startedAt == null)
                    throw new ArgumentException(
                        "Registre o início da viagem antes de concluí-la.");

                if (trip.ArrivalTime == null || trip.ArrivalTime == default)
                    throw new ArgumentException(
                        "Informe a data e o horário reais de chegada para concluir a viagem.");

                if (trip.ArrivalTime.Value > DateTime.UtcNow)
                    throw new ArgumentException(
                        "A chegada real não pode estar no futuro.");

                if (trip.ArrivalTime.Value < startedAt.Value)
                    throw new ArgumentException(
                        "A chegada não pode ser anterior ao início da viagem.");

                if (trip.LimitPassengers <= 0)
                    throw new ArgumentException(
                        "Informe a quantidade de passageiros transportados para concluir a viagem.");

                var calculatedDuration = (int)Math.Floor(
                    (trip.ArrivalTime.Value - startedAt.Value).TotalMinutes);

                if (calculatedDuration <= 0)
                    throw new ArgumentException(
                        "A duração da viagem concluída deve ser maior que zero minuto.");

                if (trip.Duration != calculatedDuration)
                    throw new ArgumentException(
                        $"A duração informada deve corresponder ao tempo real da viagem: {calculatedDuration} minuto(s).");

                existingTrip.Status = Completed;
                existingTrip.StartedAt = startedAt;
                existingTrip.ArrivalTime = trip.ArrivalTime.Value;
                existingTrip.Duration = calculatedDuration;
                existingTrip.LimitPassengers = trip.LimitPassengers;
                existingTrip.Passengers = trip.Passengers ?? new List<string>();
            }

            SynchronizePlannedDuration(existingTrip);

            existingTrip.Id = id;
            var updatedTrip = await _tripRepository.UpdateTripAsync(id, existingTrip);
            if (updatedTrip != null)
                await RecordAuditAsync(updatedTrip, "Updated", requestedStatus == Cancelled ? "Cancelamento da viagem" : "Alteração da viagem", before, updatedTrip);
            return updatedTrip == null ? null : _mapper.Map<TripDTOAPI>(updatedTrip);

            var updatedTrip = await _tripRepository.UpdateTripAsync(
                id,
                existingTrip);

            if (updatedTrip == null)
                return null;

            SynchronizePlannedDuration(updatedTrip);

            return _mapper.Map<TripDTOAPI>(updatedTrip);
        }

        public async Task<bool> DeleteTripAsync(string? id)
        {
            if (string.IsNullOrWhiteSpace(id)) return false;
            var existing = await _tripRepository.GetTripByIdAsync(id);
            var deleted = await _tripRepository.DeleteTripAsync(id);
            if (deleted && existing != null)
                await RecordAuditAsync(existing, "Deleted", "Exclusão da viagem", existing.ToBsonDocument(), existing);
            return deleted;
        }

        public async Task<IEnumerable<TripAuditDB>> GetAuditAsync(string? id)
        {
            if (string.IsNullOrWhiteSpace(id) || _auditRepository is null) return [];
            return await _auditRepository.GetByTripIdAsync(id);
        }

        private async Task RecordAuditAsync(TripDB trip, string action, string? reason, BsonDocument? before, TripDB after)
        {
            if (_auditRepository is null)
                throw new InvalidOperationException("O repositório de auditoria de viagem não foi configurado.");
            var afterDocument = after.ToBsonDocument();
            var audit = new TripAuditDB
            {
                TripId = trip.Id!,
                Action = action,
                OccurredAtUtc = DateTime.UtcNow,
                PerformedBy = GetCurrentActor(),
                Reason = reason,
                Snapshot = afterDocument,
                Changes = BuildChanges(before, afterDocument)
            };
            await _auditRepository.CreateAsync(audit);
        }

        private static List<TripAuditChangeDB> BuildChanges(BsonDocument? before, BsonDocument after)
        {
            var changes = new List<TripAuditChangeDB>();
            if (before is null)
            {
                foreach (var field in after.Elements)
                    changes.Add(new TripAuditChangeDB { Field = field.Name, NewValue = field.Value.ToJson() });
                return changes;
            }
            var names = before.Names.Union(after.Names, StringComparer.Ordinal).Distinct(StringComparer.Ordinal);
            foreach (var name in names)
            {
                var hasOld = before.TryGetValue(name, out var oldValue);
                var hasNew = after.TryGetValue(name, out var newValue);
                var oldText = hasOld ? oldValue.ToJson() : null;
                var newText = hasNew ? newValue.ToJson() : null;
                if (string.Equals(oldText, newText, StringComparison.Ordinal)) continue;
                changes.Add(new TripAuditChangeDB { Field = name, OldValue = oldText, NewValue = newText });
            }
            return changes;
        }

        private string GetCurrentActor()
        {
            var user = _httpContextAccessor?.HttpContext?.User;
            var actor = user?.FindFirst(ClaimTypes.NameIdentifier)?.Value ?? user?.FindFirst("sub")?.Value ?? user?.FindFirst(ClaimTypes.Email)?.Value ?? user?.Identity?.Name;
            return string.IsNullOrWhiteSpace(actor) ? "system" : actor;
            if (string.IsNullOrWhiteSpace(id))
                return false;

            return await _tripRepository.DeleteTripAsync(id);
        }

        private async Task EnsureNoMaintenanceConflictAsync(
            string? busId,
            DateTime departure,
            int durationMinutes)
        {
            if (string.IsNullOrWhiteSpace(busId))
                throw new ArgumentException("Informe o ônibus da viagem.");

            if (_maintenanceRepository == null)
                return;

            var tripDate = NormalizeUtc(departure).Date;
            var maintenanceItems = await _maintenanceRepository.GetAllAsync();

            foreach (var maintenance in maintenanceItems)
            {
                if (maintenance.IsDeleted)
                    continue;

                if (!string.Equals(
                    maintenance.BusId,
                    busId,
                    StringComparison.OrdinalIgnoreCase))
                    continue;

                if (!string.Equals(
                        maintenance.Status,
                        "Agendada",
                        StringComparison.OrdinalIgnoreCase)
                    && !string.Equals(
                        maintenance.Status,
                        "Em andamento",
                        StringComparison.OrdinalIgnoreCase))
                    continue;

                var maintenanceDate = NormalizeUtc(maintenance.ServiceDate).Date;

                if (tripDate == maintenanceDate)
                {
                    throw new ArgumentException(
                        $"O ônibus possui manutenção ativa na data solicitada ({maintenance.ServiceType}).");
                }
            }
        }

        private async Task ValidateResourceAvailabilityAsync(
            string? busId,
            string? driverId,
            DateTime departureTime,
            int plannedDuration,
            string? ignoredTripId)
        {
            if (string.IsNullOrWhiteSpace(busId)
                || string.IsNullOrWhiteSpace(driverId))
            {
                throw new ArgumentException(
                    "Informe o ônibus e o motorista da viagem.");
            }

            ValidatePlannedDuration(plannedDuration);

            var departureStart = NormalizeUtc(departureTime);
            var departureEnd = departureStart.AddMinutes(plannedDuration);

            var trips = await _tripRepository.GetAllTripsAsync();

            foreach (var existing in trips)
            {
                if (!string.IsNullOrWhiteSpace(ignoredTripId)
                    && string.Equals(
                        existing.Id,
                        ignoredTripId,
                        StringComparison.OrdinalIgnoreCase))
                    continue;

                var existingStatus = NormalizeStatus(existing.Status);

                if (existingStatus is Completed or Cancelled)
                    continue;

                var existingDuration = GetPlannedDuration(existing);

                if (existingDuration <= 0)
                    continue;

                var existingStart = NormalizeUtc(existing.DepartureTime);
                var existingEnd = existingStart.AddMinutes(existingDuration);

                if (!IntervalsOverlap(
                    departureStart,
                    departureEnd,
                    existingStart,
                    existingEnd))
                    continue;

                if (string.Equals(
                    existing.BusId,
                    busId,
                    StringComparison.OrdinalIgnoreCase))
                {
                    throw new ArgumentException(
                        "O ônibus selecionado já está alocado em outra viagem no mesmo período.");
                }

                if (string.Equals(
                    existing.DriverId,
                    driverId,
                    StringComparison.OrdinalIgnoreCase))
                {
                    throw new ArgumentException(
                        "O motorista selecionado já está alocado em outra viagem no mesmo período.");
                }
            }
        }

        private static int GetPlannedDuration(TripDB trip)
        {
            return trip.PlannedDuration;
        }

        private static void SynchronizePlannedDuration(TripDB trip)
        {
            var duration = GetPlannedDuration(trip);

            if (duration <= 0)
                return;

            trip.PlannedDuration = duration;
        }

        private static void ValidatePlannedDuration(int plannedDuration)
        {
            if (plannedDuration <= 0 || plannedDuration > 1440)
            {
                throw new ArgumentException(
                    "A duração planejada da viagem deve estar entre 1 e 1440 minutos.");
            }
        }

        private static DateTime NormalizeUtc(DateTime value)
        {
            return value.Kind switch
            {
                DateTimeKind.Utc => value,
                DateTimeKind.Local => value.ToUniversalTime(),
                _ => DateTime.SpecifyKind(value, DateTimeKind.Utc)
            };
        }

        private static DateTime GetMaintenanceStartUtc(
            DateTime serviceDate,
            DateTime serviceStartTime)
        {
            var localDate = DateTime.SpecifyKind(
                serviceDate.Date.Add(serviceStartTime.TimeOfDay),
                DateTimeKind.Unspecified);

            TimeZoneInfo timeZone;

            try
            {
                timeZone = TimeZoneInfo.FindSystemTimeZoneById(
                    "America/Sao_Paulo");
            }
            catch (TimeZoneNotFoundException)
            {
                timeZone = TimeZoneInfo.FindSystemTimeZoneById(
                    "E. South America Standard Time");
            }

            return TimeZoneInfo.ConvertTimeToUtc(localDate, timeZone);
        }

        private static bool IntervalsOverlap(
            DateTime firstStart,
            DateTime firstEnd,
            DateTime secondStart,
            DateTime secondEnd)
        {
            return firstStart < secondEnd && secondStart < firstEnd;
        }

        private static string NormalizeStatus(string? status)
        {
            if (string.IsNullOrWhiteSpace(status))
                return Scheduled;

            return status.Trim().ToLowerInvariant() switch
            {
                "agendada" => Scheduled,
                "em andamento" => InProgress,
                "concluída" or "concluida" => Completed,
                "cancelada" => Cancelled,
                _ => throw new ArgumentException("Status de viagem inválido.")
            };
        }

        private static bool IsAllowedTransition(
            string current,
            string requested)
        {
            return current switch
            {
                Scheduled => requested is InProgress or Completed or Cancelled,
                InProgress => requested is Completed or Cancelled,
                _ => false
            };
        }

        private async Task<TripDetailsDTOAPI> BuildTripDetailsAsync(
            TripDB trip)
        {
            var details = new TripDetailsDTOAPI { Id = trip.Id, UserId = trip.UserId, DepartureTime = trip.DepartureTime, StartedAt = trip.StartedAt, ArrivalTime = trip.ArrivalTime, Duration = trip.Duration, LimitPassengers = trip.LimitPassengers, Status = string.IsNullOrWhiteSpace(trip.Status) ? Scheduled : trip.Status };
            if (!string.IsNullOrWhiteSpace(trip.BusId)) { var bus = await _busRepository.GetBusByIdAsync(trip.BusId); if (bus != null) details.Bus = new BusDetailsDTOAPI { Id = bus.Id, Number = bus.Number, LicensePlate = bus.Plate, Model = bus.Line, Capacity = bus.Capacity }; }
            if (!string.IsNullOrWhiteSpace(trip.DriverId)) { var driver = await _driverRepository.GetDriverByIdAsync(trip.DriverId); if (driver != null) details.Driver = new DriverDetailsDTOAPI { Id = driver.Id, Name = driver.Name, LicenseNumber = driver.Cpf }; }
            if (!string.IsNullOrWhiteSpace(trip.RouteId)) { var route = await _routeRepository.GetRouteByIdAsync(trip.RouteId); if (route != null) details.Route = new RouteDetailsDTOAPI { Id = route.Id, Name = route.Name, Origin = route.Origin, Destination = route.Destination }; }
            var tripPassengers = await _tripPassengerRepository.GetByTripIdAsync(trip.Id ?? string.Empty);
            var passengerIds = tripPassengers.Select(item => item.PassengerId).Where(passengerId => !string.IsNullOrWhiteSpace(passengerId)).Select(passengerId => passengerId!).Distinct().ToList();
            if (passengerIds.Count == 0 && trip.Passengers != null) passengerIds = trip.Passengers.Where(passengerId => !string.IsNullOrWhiteSpace(passengerId)).Select(passengerId => passengerId!).Distinct().ToList();
            foreach (var passengerId in passengerIds) { var passenger = await _passengerRepository.GetPassengerByIdAsync(passengerId); if (passenger == null) continue; details.Passengers.Add(new PassengerDetailsDTOAPI { Id = passenger.Id, Name = passenger.Name, Cpf = passenger.Cpf, Email = passenger.Email, Phone = passenger.Phone }); }
            var plannedDuration = GetPlannedDuration(trip);

            var details = new TripDetailsDTOAPI
            {
                Id = trip.Id,
                UserId = trip.UserId,
                DepartureTime = trip.DepartureTime,
                PlannedDuration = plannedDuration,
                StartedAt = trip.StartedAt,
                ArrivalTime = trip.ArrivalTime,
                Duration = trip.Duration,
                LimitPassengers = trip.LimitPassengers,
                Status = string.IsNullOrWhiteSpace(trip.Status)
                    ? Scheduled
                    : trip.Status
            };

            if (!string.IsNullOrWhiteSpace(trip.BusId))
            {
                var bus = await _busRepository.GetBusByIdAsync(trip.BusId);

                if (bus != null)
                {
                    details.Bus = new BusDetailsDTOAPI
                    {
                        Id = bus.Id,
                        Number = bus.Number,
                        LicensePlate = bus.Plate,
                        Model = bus.Line,
                        Capacity = bus.Capacity
                    };
                }
            }

            if (!string.IsNullOrWhiteSpace(trip.DriverId))
            {
                var driver = await _driverRepository.GetDriverByIdAsync(
                    trip.DriverId);

                if (driver != null)
                {
                    details.Driver = new DriverDetailsDTOAPI
                    {
                        Id = driver.Id,
                        Name = driver.Name,
                        LicenseNumber = driver.Cpf
                    };
                }
            }

            if (!string.IsNullOrWhiteSpace(trip.RouteId))
            {
                var route = await _routeRepository.GetRouteByIdAsync(
                    trip.RouteId);

                if (route != null)
                {
                    details.Route = new RouteDetailsDTOAPI
                    {
                        Id = route.Id,
                        Name = route.Name,
                        Origin = route.Origin,
                        Destination = route.Destination
                    };
                }
            }

            var tripPassengers = await _tripPassengerRepository.GetByTripIdAsync(
                trip.Id ?? string.Empty);

            var passengerIds = tripPassengers
                .Select(item => item.PassengerId)
                .Where(passengerId => !string.IsNullOrWhiteSpace(passengerId))
                .Select(passengerId => passengerId!)
                .Distinct()
                .ToList();

            if (passengerIds.Count == 0 && trip.Passengers != null)
            {
                passengerIds = trip.Passengers
                    .Where(passengerId => !string.IsNullOrWhiteSpace(passengerId))
                    .Distinct()
                    .ToList();
            }

            foreach (var passengerId in passengerIds)
            {
                var passenger = await _passengerRepository.GetPassengerByIdAsync(
                    passengerId);

                if (passenger == null)
                    continue;

                details.Passengers.Add(new PassengerDetailsDTOAPI
                {
                    Id = passenger.Id,
                    Name = passenger.Name,
                    Cpf = passenger.Cpf,
                    Email = passenger.Email,
                    Phone = passenger.Phone
                });
            }

            return details;
        }
    }
}