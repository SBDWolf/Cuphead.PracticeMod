package main

// Interleave bottom-up Unity RGB frames and stereo PCM in a streaming AVI.
// This gives FFmpeg a single, private stdin on Windows, Wine and macOS.
import (
	"bytes"
	"encoding/binary"
	"io"
)

var le = binary.LittleEndian

type format struct {
	Width, Height, OutWidth, OutHeight, FPS, Mbps, Rate, Limit int32
}

func (f format) pixels() int { return int(f.Width) * int(f.Height) * 3 }
func (f format) valid() bool {
	for _, d := range []int32{f.Width, f.Height, f.OutWidth, f.OutHeight} {
		if d < 1 || d > 8192 {
			return false
		}
	}
	return f.OutWidth%2 == 0 && f.OutHeight%2 == 0 && (f.FPS == 30 || f.FPS == 60) &&
		f.Mbps > 0 && f.Mbps <= 100 && (f.Rate == 0 || f.Rate >= 8000 && f.Rate <= 192000) && f.Limit >= 256 && f.Limit <= 4096
}

func header(f format) []byte {
	var b bytes.Buffer
	write := func(v ...int32) { binary.Write(&b, le, v) }
	list := func(tag string, body func()) {
		b.WriteString("LIST")
		offset := b.Len()
		write(0)
		b.WriteString(tag)
		body()
		le.PutUint32(b.Bytes()[offset:], uint32(b.Len()-offset-4))
	}
	streams := int32(1)
	if f.Rate > 0 {
		streams++
	}
	stride := (3*f.Width + 3) & ^int32(3)
	size := stride * f.Height
	b.WriteString("RIFF")
	write(-1)
	b.WriteString("AVI ")
	list("hdrl", func() {
		b.WriteString("avih")
		write(56, 1000000/f.FPS, 0, 0, 0x100, 0, 0, streams, size, f.Width, f.Height, 0, 0, 0, 0)
		list("strl", func() {
			b.WriteString("strh")
			write(56)
			b.WriteString("vidsDIB ")
			write(0, 0, 0, 1, f.FPS, 0, 0, size, -1, 0, 0, f.Width|f.Height<<16)
			b.WriteString("strf")
			write(40, 40, f.Width, f.Height, 1|24<<16, 0, size, 0, 0, 0, 0)
		})
		if f.Rate > 0 {
			list("strl", func() {
				b.WriteString("strh")
				write(56)
				b.WriteString("auds")
				write(0, 0, 0, 0, 1, f.Rate, 0, 0, 16384, -1, 4, 0, 0)
				b.WriteString("strf")
				write(16, 1|2<<16, f.Rate, 4*f.Rate, 4|16<<16)
			})
		}
	})
	b.WriteString("LIST")
	write(-1)
	b.WriteString("movi")
	return b.Bytes()
}

func chunk(out io.Writer, tag string, data []byte) error {
	var prefix [8]byte
	copy(prefix[:], tag)
	le.PutUint32(prefix[4:], uint32(len(data)))
	if _, err := out.Write(prefix[:]); err != nil {
		return err
	}
	_, err := out.Write(data)
	return err
}

// AVI requires BGR and four-byte row alignment. Convert outside Unity.
func (f format) convert(dst, src []byte, width, height int) {
	row := int(f.Width) * 3
	stride := (row + 3) & ^3
	// Window resize during an attempt: fit the new image to the initial
	// canvas. Keep the encoder, audio timeline and preceding frames intact.
	if width != int(f.Width) || height != int(f.Height) {
		clear(dst)
		w, h := int(f.Width), int(f.Height)
		fitW, fitH := min(w, h*width/height), min(h, w*height/width)
		for y := 0; y < fitH; y++ {
			line := (y+(h-fitH)/2)*stride + (w-fitW)/2*3
			base := y * height / fitH * width
			for x := 0; x < fitW; x++ {
				i, j := (base+x*width/fitW)*3, line+x*3
				dst[j], dst[j+1], dst[j+2] = src[i+2], src[i+1], src[i]
			}
		}
		return
	}
	for y := 0; y < int(f.Height); y++ {
		a, b := src[y*row:][:row], dst[y*stride:][:row]
		for x := 0; x < row; x += 3 {
			b[x], b[x+1], b[x+2] = a[x+2], a[x+1], a[x]
		}
	}
}
