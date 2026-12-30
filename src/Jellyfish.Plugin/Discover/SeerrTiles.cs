namespace Jellyfish.Plugin;

// The studios, the networks, their logos and the colors of the genres are those of Seerr 3.5.2
// (https://github.com/seerr-team/seerr, src/components/Discover), under this license:
//
// MIT License
//
// Copyright (c) 2020 sct
//
// Permission is hereby granted, free of charge, to any person obtaining a copy
// of this software and associated documentation files (the "Software"), to deal
// in the Software without restriction, including without limitation the rights
// to use, copy, modify, merge, publish, distribute, sublicense, and/or sell
// copies of the Software, and to permit persons to whom the Software is
// furnished to do so, subject to the following conditions:
//
// The above copyright notice and this permission notice shall be included in all
// copies or substantial portions of the Software.
//
// THE SOFTWARE IS PROVIDED "AS IS", WITHOUT WARRANTY OF ANY KIND, EXPRESS OR
// IMPLIED, INCLUDING BUT NOT LIMITED TO THE WARRANTIES OF MERCHANTABILITY,
// FITNESS FOR A PARTICULAR PURPOSE AND NONINFRINGEMENT. IN NO EVENT SHALL THE
// AUTHORS OR COPYRIGHT HOLDERS BE LIABLE FOR ANY CLAIM, DAMAGES OR OTHER
// LIABILITY, WHETHER IN AN ACTION OF CONTRACT, TORT OR OTHERWISE, ARISING FROM,
// OUT OF OR IN CONNECTION WITH THE SOFTWARE OR THE USE OR OTHER DEALINGS IN THE
// SOFTWARE.

/// <summary>The tiles of the Discover page that do not change.</summary>
internal static class SeerrTiles
{
    public static readonly IReadOnlyList<Company> Studios =
    [
        new(2, "Disney", "/wdrCwmRnLFJhEoH8GSfymY85KHT.png"),
        new(127928, "20th Century Studios", "/h0rjX5vjW5r8yEnUBStFarjcLT4.png"),
        new(34, "Sony Pictures", "/GagSvqWlyPdkFHMfQ3pNq6ix9P.png"),
        new(174, "Warner Bros. Pictures", "/ky0xOc5OrhzkZ1N6KyUxacfQsCk.png"),
        new(33, "Universal", "/8lvHyhjr8oUKOOy2dKXoALWKdp0.png"),
        new(4, "Paramount", "/fycMZt242LVjagMByZOLUGbCvv3.png"),
        new(3, "Pixar", "/1TjvGVDMYsj6JBxOAkUHpPEwLf7.png"),
        new(521, "Dreamworks", "/kP7t6RwGz2AvvTkvnI1uteEwHet.png"),
        new(420, "Marvel Studios", "/hUzeosd33nzE5MCNsZxCGEKTXaQ.png"),
        new(9993, "DC", "/2Tc1P3Ac8M479naPp1kYT3izLS5.png"),
        new(41077, "A24", "/1ZXsGaFPgrgS6ZZGS37AqD5uU12.png")
    ];

    public static readonly IReadOnlyList<Company> Networks =
    [
        new(213, "Netflix", "/wwemzKWzjKYJFfCeiB57q3r4Bcm.png"),
        new(2739, "Disney+", "/gJ8VX6JSu3ciXHuC2dDGAo2lvwM.png"),
        new(1024, "Prime Video", "/ifhbNuuVnlwYy5oXA5VIb2YR8AZ.png"),
        new(2552, "Apple TV+", "/4KAy34EHvRM25Ih8wb82AuGU7zJ.png"),
        new(453, "Hulu", "/pqUTCleNUiTLAVlelGxUgWn1ELh.png"),
        new(49, "HBO", "/tuomPhY2UtuPTqqFnKMVHvSb724.png"),
        new(4353, "Discovery+", "/1D1bS3Dyw4ScYnFWTlBOvJXC3nb.png"),
        new(2, "ABC", "/ndAvF4JLsliGreX87jAc9GdjmJY.png"),
        new(19, "FOX", "/1DSpHrWyOORkL9N2QHX7Adt31mQ.png"),
        new(359, "Cinemax", "/6mSHSquNpfLgDdv6VnOOvC5Uz2h.png"),
        new(174, "AMC", "/pmvRmATOCaDykE6JrVoeYxlFHw3.png"),
        new(67, "Showtime", "/Allse9kbjiP6ExaQrnSpIhkurEi.png"),
        new(318, "Starz", "/8GJjw3HHsAJYwIWKIPBPfqMxlEa.png"),
        new(71, "The CW", "/ge9hzeaU7nMtQ4PjkFlc68dGAJ9.png"),
        new(6, "NBC", "/o3OedEP0f9mfZr33jz2BfXOUK5.png"),
        new(16, "CBS", "/nm8d7P7MJNiBLdgIzUK0gkuEA4r.png"),
        new(4330, "Paramount+", "/fi83B1oztoS47xxcemFdPMhIzK.png"),
        new(4, "BBC One", "/mVn7xESaTNmjBUyUtGNvDQd3CT1.png"),
        new(56, "Cartoon Network", "/c5OC6oVCg6QP4eqzW6XIq17CQjI.png"),
        new(80, "Adult Swim", "/9AKyspxVzywuaMuZ1Bvilu8sXly.png"),
        new(13, "Nickelodeon", "/ikZXxg6GnwpzqiZbRPhJGaZapqB.png"),
        new(3353, "Peacock", "/gIAcGTjKKr0KOHL5s4O36roJ8p7.png")
    ];

    /// <summary>Dark and light tone of each genre of TMDB; 0 for the others.</summary>
    public static readonly IReadOnlyDictionary<int, (string Dark, string Light)> Genres = new Dictionary<int, (string Dark, string Light)>
    {
        [0] = ("1F2937", "D1D5DB"),
        [28] = ("991B1B", "FCA5A5"),
        [12] = ("480c8b", "a96bef"),
        [16] = ("032541", "01b4e4"),
        [35] = ("92400E", "FCD34D"),
        [80] = ("1F2937", "2864d2"),
        [99] = ("065F46", "6EE7B7"),
        [18] = ("9D174D", "F9A8D4"),
        [10751] = ("777e0d", "e4ed55"),
        [14] = ("1F2937", "60A5FA"),
        [36] = ("92400E", "FCD34D"),
        [27] = ("1F2937", "D1D5DB"),
        [10402] = ("032541", "01b4e4"),
        [9648] = ("5B21B6", "C4B5FD"),
        [10749] = ("9D174D", "F9A8D4"),
        [878] = ("1F2937", "60A5FA"),
        [10770] = ("991B1B", "FCA5A5"),
        [53] = ("1F2937", "D1D5DB"),
        [10752] = ("1F2937", "F87171"),
        [37] = ("92400E", "FCD34D"),
        [10759] = ("480c8b", "a96bef"),
        [10762] = ("032541", "01b4e4"),
        [10763] = ("1F2937", "D1D5DB"),
        [10764] = ("552c01", "d47c1d"),
        [10765] = ("1F2937", "60A5FA"),
        [10766] = ("9D174D", "F9A8D4"),
        [10767] = ("065F46", "6EE7B7"),
        [10768] = ("1F2937", "F87171"),
    };

    public sealed record Company(int Id, string Name, string Logo);
}
