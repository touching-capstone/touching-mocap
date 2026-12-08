package com.touching.server.lesson;

import jakarta.persistence.Column;
import jakarta.persistence.Entity;
import jakarta.persistence.GeneratedValue;
import jakarta.persistence.GenerationType;
import jakarta.persistence.Id;
import jakarta.persistence.Table;
import jakarta.persistence.UniqueConstraint;
import java.time.Instant;

/** 수강생의 체크포인트 연습 결과: 어느 구간을 몇 바퀴 돌았고, "다른 곳" 없이 돈 적이 있는가(통과) */
@Entity
@Table(name = "practice", uniqueConstraints = @UniqueConstraint(columnNames = {"checkpointId", "accountId"}))
public class Practice {

    @Id
    @GeneratedValue(strategy = GenerationType.IDENTITY)
    private Long id;

    @Column(nullable = false)
    private Long checkpointId;

    @Column(nullable = false)
    private Long accountId;

    @Column(nullable = false)
    private float fromSec;

    @Column(nullable = false)
    private float toSec;

    /** 지금까지 돈 바퀴 수 (쌓인다) */
    @Column(nullable = false)
    private int loops;

    /** 다른 곳 없이 돈 바퀴 수 (쌓인다) */
    @Column(nullable = false)
    private int cleanLoops;

    /** 처음 통과한 때. 아직이면 null */
    private Instant passedAt;

    @Column(nullable = false)
    private Instant updatedAt;

    protected Practice() {
    }

    public Practice(Long checkpointId, Long accountId) {
        this.checkpointId = checkpointId;
        this.accountId = accountId;
    }

    public void add(float fromSec, float toSec, int loops, int cleanLoops) {
        this.fromSec = fromSec;
        this.toSec = toSec;
        this.loops += loops;
        this.cleanLoops += cleanLoops;
        if (cleanLoops > 0 && passedAt == null) passedAt = Instant.now();
        this.updatedAt = Instant.now();
    }

    public Long getCheckpointId() { return checkpointId; }
    public Long getAccountId() { return accountId; }
    public float getFromSec() { return fromSec; }
    public float getToSec() { return toSec; }
    public int getLoops() { return loops; }
    public int getCleanLoops() { return cleanLoops; }
    public Instant getPassedAt() { return passedAt; }
}
