package main

import (
	"bufio"
	"bytes"
	"encoding/binary"
	"errors"
	"io"
	"math"
	"os"
	"os/exec"
	"path/filepath"
	"strings"
	"testing"
)

func TestBudgetAcrossAttemptsAndSave(t *testing.T) {
	a, b := &replay{limit: 2 * block}, &replay{limit: 2 * block}
	a.refs.Store(2) // previous run and a save in progress
	b.refs.Store(1)
	if _, err := a.Write(make([]byte, block)); err != nil {
		t.Fatal(err)
	}
	a.release()
	if n, err := b.Write(make([]byte, block+1)); n != block || !errors.Is(err, limitError) || !b.full.Load() {
		t.Fatal(n, err)
	}
	if len(a.blocks) != 1 || used.Load() != 2*block {
		t.Fatal("save lost ownership")
	}
	a.release()
	b.release()
	if used.Load() != 0 {
		t.Fatal("buffer leaked")
	}
}

func TestPackets(t *testing.T) {
	for _, bad := range []string{"F", "B", "X", "E", "P", "P\x06"} {
		if err := session(bufio.NewReader(strings.NewReader(bad))); err == nil {
			t.Fatal("invalid packet accepted")
		}
	}
}

func TestPresetKeyframes(t *testing.T) {
	var err error
	encoder, err = exec.LookPath("ffmpeg")
	if err != nil {
		t.Skip("FFmpeg not installed")
	}
	if _, err = exec.LookPath("ffprobe"); err != nil {
		t.Skip("ffprobe not installed")
	}
	for id, name := range encodingPresets {
		t.Run(name, func(t *testing.T) {
			folder = t.TempDir()
			fps := int32(30 + 30*(id%2))
			var commands bytes.Buffer
			for _, packet := range []any{
				[2]byte{'P', byte(id)}, format{160, 90, 160, 90, fps, 4, 0, 256},
				byte('F'), [2]int32{0, 0}, make([]byte, 160*90*3),
				byte('E'), [2]int32{2 * fps, 0}, []byte("S2026-03-04 05-06-07Q"),
			} {
				if err := binary.Write(&commands, le, packet); err != nil {
					t.Fatal(err)
				}
			}
			if err := session(bufio.NewReader(&commands)); err != nil {
				t.Fatal(err)
			}
			path := filepath.Join(folder, "2026-03-04 05-06-07.mp4")
			out, err := exec.Command("ffprobe", "-v", "error", "-show_entries", "packet=flags", "-of", "csv=p=0", path).Output()
			flags := strings.Fields(string(out))
			if err != nil || len(flags) != int(2*fps)+1 {
				t.Fatal(len(flags), err)
			}
			for i, flag := range flags {
				if strings.Contains(flag, "K") != (i == 0 || i == int(2*fps)) {
					t.Fatalf("unexpected keyframe flag at packet %d: %s", i, flag)
				}
			}
		})
	}
}

func TestResizeAndVideoOnly(t *testing.T) {
	var err error
	encoder, err = exec.LookPath("ffmpeg")
	if err != nil {
		t.Skip("FFmpeg not installed")
	}
	folder = filepath.Join(t.TempDir(), "Recordings")
	var commands bytes.Buffer
	send := func(v any) {
		if err := binary.Write(&commands, le, v); err != nil {
			t.Fatal(err)
		}
	}
	send(byte('B'))
	send(format{320, 180, 854, 480, 30, 4, 0, 256})
	send(byte('F'))
	send([2]int32{0, 0})
	send(make([]byte, 320*180*3))
	send(byte('R'))
	send([2]int32{101, 100})
	send(byte('F'))
	send([2]int32{15, 0})
	send(make([]byte, 101*100*3))
	send(byte('E'))
	send([2]int32{29, 0})
	send(byte('S'))
	send([]byte("2026-03-04 05-06-07"))
	send(byte('Q'))
	if err := session(bufio.NewReader(&commands)); err != nil {
		t.Fatal(err)
	}
	path := filepath.Join(folder, "2026-03-04 05-06-07.mp4")
	if _, err := exec.LookPath("ffprobe"); err == nil {
		info, err := exec.Command("ffprobe", "-v", "error", "-show_entries", "stream=codec_name,width,height,nb_frames", "-of", "csv", path).Output()
		if err != nil || strings.TrimSpace(string(info)) != "stream,h264,854,480,30" {
			t.Fatal(string(info), err)
		}
	}
}

// Test the actual protocol and codec with synthetic images and audio. No game,
// microphone, desktop capture or installed mod is needed.
func TestSaveDuringNextAttempt(t *testing.T) {
	var err error
	encoder, err = exec.LookPath("ffmpeg")
	if err != nil {
		t.Skip("FFmpeg not installed")
	}
	if _, err = exec.LookPath("ffprobe"); err != nil {
		t.Skip("ffprobe not installed")
	}
	folder = filepath.Join(t.TempDir(), "Test Recordings")
	reader, writer := io.Pipe()
	done := make(chan error, 1)
	go func() { done <- session(bufio.NewReader(reader)); reader.Close() }()
	defer writer.Close()
	send := func(v any) {
		if err := binary.Write(writer, le, v); err != nil {
			t.Fatal(err)
		}
	}
	start := func(rate int32) { send([2]byte{'P', 2}); send(format{161, 90, 320, 180, 60, 8, rate, 256}) }
	frame := func(i int32, withAudio bool) {
		send(byte('F'))
		send(i)
		if withAudio {
			send(int32(3200))
			pcm := make([]int16, 1600)
			for j := 0; j < len(pcm); j += 2 {
				pcm[j] = int16(math.Sin(float64(j)*0.07) * 16000)
				pcm[j+1] = pcm[j]
			}
			send(pcm)
		} else {
			send(int32(0))
		}
		rgb := make([]byte, 161*90*3)
		for n := 0; n < len(rgb); n += 3 {
			if n < len(rgb)/2 {
				rgb[n+2] = 255
			} else {
				rgb[n] = 255
			}
		}
		send(rgb)
	}
	end := func(i int32) { send(byte('E')); send(i); send(int32(0)) }
	start(48000)
	for i := int32(0); i < 60; i++ {
		if i != 18 {
			frame(i, true)
		}
	}
	end(59)
	start(0)
	frame(0, false)
	if _, err = os.Stat(folder); !os.IsNotExist(err) {
		t.Fatal("wrote before save")
	}
	send(byte('S'))
	send([]byte("2026-03-04 05-06-07"))
	end(4)
	send(byte('Q'))
	if err = <-done; err != nil {
		t.Fatal(err)
	}
	if used.Load() != 0 {
		t.Fatal("buffer leaked on exit")
	}
	path := filepath.Join(folder, "2026-03-04 05-06-07.mp4")
	info, err := exec.Command("ffprobe", "-v", "error", "-show_entries", "stream=codec_name,avg_frame_rate,nb_frames", "-of", "csv", path).Output()
	if err != nil || !bytes.Contains(info, []byte("h264,60/1,60")) || !bytes.Contains(info, []byte("aac")) {
		t.Fatal(string(info), err)
	}
	rgb, err := ffmpeg("-i", path, "-frames:v", "1", "-pix_fmt", "rgb24", "-f", "rawvideo", "-").Output()
	if err != nil || len(rgb) != 320*180*3 || rgb[320*40*3+120] < 200 || rgb[320*140*3+122] < 200 {
		t.Fatal("color or orientation", err)
	}
	audio, err := ffmpeg("-i", path, "-map", "0:a", "-f", "s16le", "-").Output()
	if err != nil || len(audio) < 48000*4 || len(audio) > 50000*4 || bytes.Count(audio, []byte{0}) > len(audio)/2 {
		t.Fatal("audio samples", err, len(audio))
	}
}
