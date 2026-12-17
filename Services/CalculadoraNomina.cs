
using NominaUnicah.Models;

namespace NominaUnicah.Services;

public class EntradaCalculo
{
    public decimal SalarioMensual { get; set; }
    public DateTime FechaIngreso { get; set; }
    public DateTime? FechaBaja { get; set; }
    public int Anio { get; set; }
    public int Mes { get; set; }
    public int DiasAusenciaSinGoce { get; set; }
    public List<HoraExtra> HorasExtra { get; set; } = new();
    public List<Ajuste> Ajustes { get; set; } = new();
    public List<Prestamo> Prestamos { get; set; } = new();
}

public class ResultadoCalculo
{
    public int DiasTrabajados { get; set; }
    public decimal SalarioDevengado { get; set; }
    public decimal DecimoCuarto { get; set; }
    public decimal HorasExtra { get; set; }
    public decimal Ajustes { get; set; }
    public decimal TotalIngresos { get; set; }
    public decimal Ihss { get; set; }
    public decimal Rap { get; set; }
    public decimal Isr { get; set; }
    public decimal Prestamos { get; set; }
    public decimal OtrasDeducciones { get; set; }
    public decimal TotalDeducciones { get; set; }
    public decimal Neto { get; set; }
}

public static class CalculadoraNomina
{
    public const int DiasMes = 30;
    public const int HorasMes = 240;

    public static decimal Redondear(decimal valor)
    {
        return Math.Round(valor, 2, MidpointRounding.AwayFromZero);
    }

    public static decimal DecimoCuarto(
        DateTime ingreso,
        DateTime? baja,
        decimal salarioMensual,
        int anio)
    {
        var inicioPeriodo = new DateTime(anio - 1, 7, 1);
        var finPeriodo = new DateTime(anio, 6, 30);

        if (ingreso > finPeriodo)
            return 0m;

        if (baja.HasValue && baja.Value <= finPeriodo)
            return 0m;

        var inicioTrabajo = ingreso > inicioPeriodo
            ? ingreso
            : inicioPeriodo;

        int diaInicio = Math.Min(inicioTrabajo.Day, 30);

        int diasInicio = inicioTrabajo.Year * 360
                       + (inicioTrabajo.Month - 1) * 30
                       + diaInicio;

        int diasFin = finPeriodo.Year * 360
                    + (finPeriodo.Month - 1) * 30
                    + 30;

        int diasTrabajados = diasFin - diasInicio + 1;
        diasTrabajados = Math.Min(360, diasTrabajados);

        if (diasTrabajados < 90)
            return 0m;

        return Redondear(salarioMensual * diasTrabajados / 360m);
    }

    public static int DiasTrabajados(DateTime ingreso, DateTime? baja, int anio, int mes, int diasAusenciaSinGoce)
    {
        var desde = 1;
        var hasta = DiasMes;

        if (ingreso.Year == anio && ingreso.Month == mes)
        {
            desde = Math.Min(ingreso.Day, DiasMes);
        }

        if (baja.HasValue && baja.Value.Year == anio && baja.Value.Month == mes)
        {
            hasta = Math.Min(baja.Value.Day, DiasMes);
        }

        var dias = hasta - desde + 1 - diasAusenciaSinGoce;
        return Math.Max(0, dias);
    }

    public static decimal ValorHora(decimal salarioMensual)
    {
        return Math.Round(salarioMensual / HorasMes, 4, MidpointRounding.AwayFromZero);
    }

    public static decimal Recargo(TipoHoraExtra tipo, ParametrosNomina parametros)
    {
        return tipo switch
        {
            TipoHoraExtra.Diurna => parametros.RecargoDiurna,
            TipoHoraExtra.Mixta => parametros.RecargoMixta,
            _ => parametros.RecargoNocturna
        };
    }

    public static decimal MontoHoraExtra(decimal salarioMensual, HoraExtra registro, ParametrosNomina parametros)
    {
        var recargo = Recargo(registro.Tipo, parametros);
        return Redondear(registro.Horas * ValorHora(salarioMensual) * (1m + recargo / 100m));
    }

    public static decimal IsrAnual(decimal salarioMensual, ParametrosNomina parametros, IEnumerable<TramoIsr> tramos)
    {
        var gravable = Math.Max(0m, salarioMensual * 12m - parametros.GastosMedicos);
        var impuesto = 0m;
        var limiteInferior = 0m;

        foreach (var tramo in tramos.OrderBy(t => t.Orden))
        {
            var limiteSuperior = tramo.Hasta ?? decimal.MaxValue;
            if (gravable > limiteInferior)
            {
                var baseTramo = Math.Min(gravable, limiteSuperior) - limiteInferior;
                impuesto += baseTramo * tramo.Tasa / 100m;
            }

            limiteInferior = limiteSuperior;
        }

        return impuesto;
    }

    public static ResultadoCalculo Calcular(EntradaCalculo entrada, ParametrosNomina parametros, IEnumerable<TramoIsr> tramos)
    {
        var resultado = new ResultadoCalculo();

        resultado.DiasTrabajados = DiasTrabajados(
            entrada.FechaIngreso, entrada.FechaBaja, entrada.Anio, entrada.Mes, entrada.DiasAusenciaSinGoce);

        resultado.SalarioDevengado = Redondear(entrada.SalarioMensual * resultado.DiasTrabajados / DiasMes);

        resultado.HorasExtra = entrada.HorasExtra
            .Sum(h => MontoHoraExtra(entrada.SalarioMensual, h, parametros));

        resultado.Ajustes = entrada.Ajustes.Where(a => a.Monto > 0).Sum(a => a.Monto);
        resultado.OtrasDeducciones = entrada.Ajustes.Where(a => a.Monto < 0).Sum(a => -a.Monto);

        resultado.DecimoCuarto = entrada.Mes == 6
            ? DecimoCuarto(
                entrada.FechaIngreso,
                entrada.FechaBaja,
                entrada.SalarioMensual,
                entrada.Anio)
            : 0m;

        var ingresosOrdinarios = resultado.SalarioDevengado
                               + resultado.HorasExtra
                               + resultado.Ajustes;

        resultado.TotalIngresos = ingresosOrdinarios + resultado.DecimoCuarto;

        var baseIhss = Math.Min(ingresosOrdinarios, parametros.TechoIhss);

        resultado.Ihss = Redondear(baseIhss * parametros.TasaIhssEm / 100m)
                       + Redondear(baseIhss * parametros.TasaIhssIvm / 100m);

        var excedente = Math.Max(0m, ingresosOrdinarios - parametros.TechoIhss);
        resultado.Rap = Redondear(excedente * parametros.TasaRap / 100m);

        var isrAnual = IsrAnual(entrada.SalarioMensual, parametros, tramos);
        resultado.Isr = Redondear(isrAnual * resultado.DiasTrabajados / (DiasMes * 12m));

        resultado.Prestamos = entrada.Prestamos
            .Where(p => p.SaldoPendiente > 0)
            .Sum(p => Math.Min(p.CuotaMensual, p.SaldoPendiente));

        resultado.TotalDeducciones = resultado.Ihss + resultado.Rap + resultado.Isr
                                   + resultado.Prestamos + resultado.OtrasDeducciones;

        resultado.Neto = resultado.TotalIngresos - resultado.TotalDeducciones;

        return resultado;
    }
}
