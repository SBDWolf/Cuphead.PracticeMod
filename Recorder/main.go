// The helper owns compressed packets. No replay data is written to disk until S.
package main

import (
	"bufio"
	"bytes"
	"encoding/binary"
	"errors"
	"fmt"
	"io"
	"os"
	"os/exec"
	"path/filepath"
	"strings"
	"sync"
	"sync/atomic"
	"time"
)

var encoder, folder string
var used atomic.Int64
var saving atomic.Bool
var saves sync.WaitGroup

// Use fixed chunks so growing or saving a replay never doubles its allocation.
const block = 256 * 1024

var limitError = errors.New("Replay memory limit reached")

type replay struct {
	limit  int64
	blocks [][]byte
	refs   atomic.Int32
	full   atomic.Bool
}

func (r *replay) release() {
	if r != nil && r.refs.Add(-1) == 0 {
		used.Add(-int64(len(r.blocks)) * block)
		r.blocks = nil
	}
}
func (r *replay) Write(p []byte) (int, error) {
	n := len(p)
	for len(p) > 0 {
		i := len(r.blocks) - 1
		if i < 0 || len(r.blocks[i]) == block {
			if used.Add(block) > r.limit {
				used.Add(-block)
				r.full.Store(true)
				return n - len(p), limitError
			}
			r.blocks = append(r.blocks, make([]byte, 0, block))
			i++
		}
		take := min(len(p), block-len(r.blocks[i]))
		r.blocks[i] = append(r.blocks[i], p[:take]...)
		p = p[take:]
	}
	return n, nil
}

func ffmpeg(args ...string) *exec.Cmd {
	c := exec.Command(encoder, append([]string{"-hide_banner", "-loglevel", "error", "-nostdin"}, args...)...)
	c.Stderr = os.Stderr
	hideWindow(c)
	return c
}

func save(r *replay, stamp string) {
	if r == nil {
		fmt.Println("No recording available")
		return
	}
	if _, err := time.Parse("2006-01-02 15-04-05", stamp); err != nil {
		fmt.Println("Invalid recording timestamp")
		return
	}
	if !saving.CompareAndSwap(false, true) {
		fmt.Println("A recording is already being saved")
		return
	}
	fmt.Println("Saving recording...")
	saves.Add(1)
	r.refs.Add(1)
	go func() {
		defer saves.Done()
		defer saving.Store(false)
		defer r.release()
		if err := export(r, stamp); err != nil {
			fmt.Fprintln(os.Stderr, err)
			fmt.Println("Recording save failed - check log")
			return
		}
		fmt.Println("Recording saved!")
	}()
}

func export(r *replay, stamp string) error {
	if err := os.MkdirAll(folder, 0755); err != nil {
		return err
	}
	path := filepath.Join(folder, stamp+".mp4")
	if _, err := os.Stat(path); !os.IsNotExist(err) {
		return errors.New("recording already exists: " + path)
	}
	// The partial file is only created on explicit save. Never overwrite another run.
	tmp, err := os.CreateTemp(folder, ".saving-*.mp4")
	if err != nil {
		return err
	}
	tmp.Close()
	defer os.Remove(tmp.Name())
	sources := make([]io.Reader, len(r.blocks))
	for i, p := range r.blocks {
		sources[i] = bytes.NewReader(p)
	}
	cmd := ffmpeg("-y", "-i", "pipe:0", "-c", "copy", tmp.Name())
	cmd.Stdin = io.MultiReader(sources...)
	if err = cmd.Run(); err != nil {
		return err
	}
	if _, err = os.Stat(path); !os.IsNotExist(err) {
		return errors.New("duplicate recording name")
	}
	return os.Rename(tmp.Name(), path)
}

type attempt struct {
	format
	width, height     int
	cmd               *exec.Cmd
	input             io.WriteCloser
	data              *replay
	raw, frame, audio []byte
	next              int64
	failed            bool
}

// Wire order matches Settings.RecordingPresets.
var encodingPresets = [...]string{"ultrafast", "superfast", "veryfast", "faster", "fast", "medium"}

func begin(f format, preset string) *attempt {
	a := &attempt{format: f, data: &replay{limit: int64(f.Limit) << 20}}
	a.data.refs.Store(1)
	a.raw = make([]byte, f.pixels())
	a.width, a.height = int(f.Width), int(f.Height)
	a.frame = make([]byte, ((int(f.Width)*3+3) & ^3)*int(f.Height))
	a.audio = make([]byte, (int(f.Rate)/int(f.FPS)+1)*4)
	scale := fmt.Sprintf("scale=%d:%d:force_original_aspect_ratio=decrease:flags=fast_bilinear,pad=%d:%d:(ow-iw)/2:(oh-ih)/2,setsar=1", f.OutWidth, f.OutHeight, f.OutWidth, f.OutHeight)
	a.cmd = ffmpeg("-f", "avi", "-i", "pipe:0", "-vf", scale, "-pix_fmt", "yuv420p",
		"-c:v", "libx264", "-preset", preset, "-threads", "4",
		"-g", fmt.Sprint(2*f.FPS), "-b:v", fmt.Sprintf("%dM", f.Mbps),
		"-c:a", "aac", "-b:a", "160k",
		"-movflags", "+frag_keyframe+delay_moov+default_base_moof", "-f", "mp4", "pipe:1")
	a.cmd.Stdout = a.data
	var err error
	a.input, err = a.cmd.StdinPipe()
	if err == nil {
		err = a.cmd.Start()
	}
	if err != nil {
		a.fail(err)
		return a
	}
	if _, err = a.input.Write(header(f)); err != nil {
		a.fail(err)
	}
	return a
}

func (a *attempt) fail(err error) {
	if a.failed {
		return
	}
	a.failed = true
	fmt.Fprintln(os.Stderr, err)
	if a.cmd.Process != nil {
		a.input.Close()
		a.cmd.Process.Kill()
		a.cmd.Wait()
	}
	if a.data.full.Load() {
		fmt.Println("Replay memory limit reached - recording stopped")
	} else {
		fmt.Println("Recording stopped - encoder error")
	}
	a.data.release()
}

// Every packet supplies an absolute frame number and the newest stereo samples.
// Repeat the previous picture across missed deadlines, keeping the real timeline.
func (a *attempt) push(index int64, pcm []byte, final bool) {
	if a.failed {
		return
	}
	fps, rate := int64(a.FPS), int64(a.Rate)
	count := index + 1 - a.next
	if count < 0 || count > fps*3600 {
		a.fail(errors.New("invalid frame gap"))
		return
	}
	need := int(((index+1)*rate/fps - a.next*rate/fps) * 4)
	offset := len(pcm) - need
	for a.next <= index {
		if !final && a.next == index {
			a.convert(a.frame, a.raw, a.width, a.height)
		}
		if err := chunk(a.input, "00db", a.frame); err != nil {
			a.fail(err)
			return
		}
		if rate > 0 {
			n := int(((a.next+1)*rate/fps - a.next*rate/fps) * 4)
			samples := a.audio[:n]
			clear(samples)
			if offset+n > 0 {
				copy(samples[max(0, -offset):], pcm[max(0, offset):offset+n])
			}
			offset += n
			if err := chunk(a.input, "01wb", samples); err != nil {
				a.fail(err)
				return
			}
		}
		a.next++
	}
}

func (a *attempt) finish() *replay {
	if a.failed {
		return nil
	}
	a.input.Close()
	err := a.cmd.Wait()
	if err != nil || len(a.data.blocks) == 0 || a.next == 0 {
		if a.data.full.Load() {
			fmt.Println("Replay memory limit reached - recording stopped")
		} else {
			fmt.Println("Recording failed - no complete replay")
		}
		a.data.release()
		return nil
	}
	return a.data
}

func session(in *bufio.Reader) error {
	var active *attempt
	var last *replay
	var sequence int
	var aborted bool
	defer func() {
		if active != nil && !active.failed {
			active.input.Close()
			active.cmd.Process.Kill()
			active.cmd.Wait()
			active.data.release()
		}
		last.release()
		saves.Wait()
	}()
	var pcm []byte
	for {
		op, err := in.ReadByte()
		if err == io.EOF {
			return nil
		}
		if err != nil {
			return err
		}
		switch op {
		case 'B', 'P':
			preset := "ultrafast" // Older mod builds send B without a preset.
			if op == 'P' {
				id, err := in.ReadByte()
				if err != nil || int(id) >= len(encodingPresets) {
					return errors.New("invalid encoding preset")
				}
				preset = encodingPresets[id]
			}
			var f format
			if active != nil || binary.Read(in, le, &f) != nil || !f.valid() {
				return errors.New("invalid recording format")
			}
			active = begin(f, preset)
			sequence++
			aborted = false
		case 'R':
			var dims [2]int32
			if active == nil || binary.Read(in, le, &dims) != nil || dims[0] < 1 || dims[1] < 1 || dims[0] > 8192 || dims[1] > 8192 {
				return errors.New("invalid display size")
			}
			active.width, active.height = int(dims[0]), int(dims[1])
			active.raw = make([]byte, active.width*active.height*3)
		case 'F', 'E':
			var h [2]int32
			if active == nil || binary.Read(in, le, &h) != nil || h[1] < 0 || h[1] > active.Rate*4*2 || h[1]%4 != 0 {
				return errors.New("invalid recording packet")
			}
			if cap(pcm) < int(h[1]) {
				pcm = make([]byte, h[1])
			}
			pcm = pcm[:h[1]]
			if _, err = io.ReadFull(in, pcm); err != nil {
				return err
			}
			if op == 'F' {
				if _, err = io.ReadFull(in, active.raw); err != nil {
					return err
				}
			}
			active.push(int64(h[0]), pcm, op == 'E')
			if op == 'F' && active.failed && !aborted {
				// Stop Unity's readbacks too. A delayed notice must never stop
				// a newer run that is already queued behind this one.
				fmt.Println("STOP", sequence)
				aborted = true
			}
			if op == 'E' {
				next := active.finish()
				active = nil
				last.release()
				last = next
			}
		case 'S':
			var stamp [19]byte
			if _, err = io.ReadFull(in, stamp[:]); err != nil {
				return err
			}
			save(last, string(stamp[:]))
		case 'Q':
			return nil
		default:
			return errors.New("unexpected recording command")
		}
	}
}

func main() {
	lowerPriority()
	if len(os.Args) != 3 {
		return
	}
	encoder, folder = os.Args[1], os.Args[2]
	// Don't pass a game's injected loader on to native tools.
	for _, k := range []string{"DYLD_INSERT_LIBRARIES", "LD_PRELOAD", "DOORSTOP_ENABLE"} {
		os.Unsetenv(k)
	}
	out, err := ffmpeg("-encoders").Output()
	if err != nil || !strings.Contains(string(out), " libx264 ") || !strings.Contains(string(out), " aac ") {
		fmt.Println("FFmpeg with libx264 and AAC required")
		return
	}
	fmt.Println("READY")
	if err := session(bufio.NewReaderSize(os.Stdin, 65536)); err != nil {
		fmt.Fprintln(os.Stderr, err)
	}
}
