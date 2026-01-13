using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;

namespace Escaneo_Wifi.Models
{
    public class Resultado
    {
        public string Ip { get; set; }
        public string Hostname { get; set; }
        public string Mac { get; set; }
        public string Fabricante { get; set; }
        public long RoundtripMs { get; set; }

        public List<int> PuertosAbiertos { get; set; } = new List<int>();
        public bool MostrandoPuertos { get; set; }

        // Propiedades de visibilidad
        public bool ShowHostname => !string.IsNullOrEmpty(Hostname);
        public bool ShowMac => !string.IsNullOrEmpty(Mac);
        public bool ShowFabricante => !string.IsNullOrEmpty(Fabricante);

        // Propiedades de progreso
        public bool EscaneandoPuertos { get; set; }
        public string ProgresoPuertos { get; set; } // Ej: "5/25"
        public double ProgresoEscaneo { get; set; } // Valor 0-1
        public string EstadoEscaneoColor => EscaneandoPuertos ? "Blue" : "Gray";

        /// <summary>
        /// Crea una copia del objeto para forzar el refresco de la UI en MAUI.
        /// </summary>
        public Resultado Clone()
        {
            // 1. Copiamos las propiedades básicas (IP, Hostname, etc.)
            var clon = (Resultado)this.MemberwiseClone();

            // 2. IMPORTANTE: Creamos una NUEVA instancia de la lista de puertos.
            // Sin esto, el BindableLayout en el XAML no detectará los puertos nuevos.
            lock (this.PuertosAbiertos)
            {
                clon.PuertosAbiertos = new List<int>(this.PuertosAbiertos);
            }

            return clon;
        }
    }
}