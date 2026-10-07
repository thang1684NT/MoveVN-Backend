using System;
using System.Threading.Tasks;
using PayOS;

class Program
{
    static async Task Main()
    {
        // KHÔNG commit key thật: đọc từ biến môi trường (giống backend .env).
        var clientId = Environment.GetEnvironmentVariable("PAYOS__ClientId")
            ?? throw new InvalidOperationException("Thiếu biến môi trường PAYOS__ClientId.");
        var apiKey = Environment.GetEnvironmentVariable("PAYOS__ApiKey")
            ?? throw new InvalidOperationException("Thiếu biến môi trường PAYOS__ApiKey.");
        var checksumKey = Environment.GetEnvironmentVariable("PAYOS__ChecksumKey")
            ?? throw new InvalidOperationException("Thiếu biến môi trường PAYOS__ChecksumKey.");

        var payOS = new PayOSClient(clientId, apiKey, checksumKey);

        long[] orderCodes = { 45260723073349, 45260723072635, 45260723070822 };

        foreach (var code in orderCodes)
        {
            try
            {
                var response = await payOS.PaymentRequests.GetAsync(code);
                Console.WriteLine($"OrderCode: {code}");
                Console.WriteLine($"  Status: {response.Status}");
                Console.WriteLine($"  Amount: {response.Amount}");
                Console.WriteLine($"  AmountPaid: {response.AmountPaid}");
            }
            catch (Exception ex)
            {
                Console.WriteLine($"OrderCode: {code} -> Error: {ex.Message}");
            }
        }
    }
}
