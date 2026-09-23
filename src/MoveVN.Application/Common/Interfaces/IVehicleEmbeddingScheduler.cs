namespace MoveVN.Application.Common.Interfaces;

public interface IVehicleEmbeddingScheduler
{
    void Enqueue(long vehicleId);
}
